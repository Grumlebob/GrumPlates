using System.Collections.Concurrent;
using System.Net.Sockets;
using GrumPlates.Infrastructure.Hosting.CacheInvalidation;
using GrumPlates.Test.TestSupport.Integration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace GrumPlates.Test.Infrastructure.Hosting.CacheInvalidation;

[Collection(TestCollectionNames.CrossNodeRedis)]
public sealed class RedisCacheInvalidationSubscriberTests(SharedIntegrationEnvironment environment)
    : IClassFixture<SharedIntegrationEnvironment>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LostConnection_AppliesInvalidationsAgainOnceRedisIsBack(bool lostBeforeSubscribing)
    {
        var direct = ConfigurationOptions.Parse(environment.RedisConnectionString);
        await using var publisherConnection = await ConnectionMultiplexer.ConnectAsync(direct);
        await using var link = new BreakableTcpLink(direct.EndPoints[0]);
        var throughLink = direct.Clone();
        throughLink.EndPoints.Clear();
        throughLink.EndPoints.Add(IPAddress.Loopback, link.Port);
        throughLink.AsyncTimeout = 1_000;
        await using var subscriberConnection = await ConnectionMultiplexer.ConnectAsync(throughLink);
        var applier = new RecordingApplier();
        var failedAttempts = new FailedAttempts();
        var channel = $"subscriber-test:{Guid.NewGuid():N}";
        using var subscriber = new RedisCacheInvalidationSubscriber(
            subscriberConnection, applier, Node("node-b", channel), failedAttempts);
        var publisher = new RedisCacheInvalidationPublisher(
            publisherConnection, Node("node-a", channel), NullLogger<RedisCacheInvalidationPublisher>.Instance);

        if (lostBeforeSubscribing) await link.BreakAsync();
        await subscriber.StartAsync(TestContext.Current.CancellationToken);
        if (lostBeforeSubscribing)
        {
            await failedAttempts.First.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }
        else
        {
            await PublishUntilAppliedAsync("before");
            await link.BreakAsync();
        }

        await publisher.PublishAsync(Message("during"), TestContext.Current.CancellationToken);
        link.Restore();
        await PublishUntilAppliedAsync("after");

        await subscriber.StopAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("during", applier.Scopes);

        Task PublishUntilAppliedAsync(string scope) => Eventually.EventuallyAsync(
            async () =>
            {
                await publisher.PublishAsync(Message(scope), TestContext.Current.CancellationToken);
                Assert.Contains(scope, applier.Scopes);
            },
            timeout: TimeSpan.FromSeconds(30));
    }

    private static IOptions<CacheInvalidationOptions> Node(string nodeId, string channel) =>
        Options.Create(new CacheInvalidationOptions { Enabled = true, NodeId = nodeId, ChannelName = channel, EnvironmentName = "Testing" });

    private static CacheInvalidationMessage Message(string scope) => new(
        CacheInvalidationOptions.MessageVersion, "GrumPlates", "Testing", "node-a", scope, Keys: [], Tags: ["books"], DateTimeOffset.UtcNow);

    private sealed class RecordingApplier : ICacheInvalidationApplier
    {
        public ConcurrentQueue<string> Scopes { get; } = new();

        public Task ApplyAsync(CacheInvalidationRequest request, CancellationToken cancellationToken = default)
        {
            Scopes.Enqueue(request.Scope);
            return Task.CompletedTask;
        }
    }

    private sealed class FailedAttempts : ILogger<RedisCacheInvalidationSubscriber>
    {
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task First => _first.Task;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) _first.TrySetResult();
        }
    }

    /// <summary>Forwards a local port to Redis and can cut every connection, like a network failure.</summary>
    private sealed class BreakableTcpLink : IAsyncDisposable
    {
        private readonly EndPoint _target;
        private readonly ConcurrentBag<TcpClient> _clients = [];
        private TcpListener _listener;
        private Task _accepting;

        public BreakableTcpLink(EndPoint target)
        {
            _target = target;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _accepting = AcceptAsync(_listener);
        }

        public int Port { get; }

        public async Task BreakAsync()
        {
            _listener.Stop();
            await _accepting;
            while (_clients.TryTake(out var client)) client.Dispose();
        }

        public void Restore()
        {
            _listener = new TcpListener(IPAddress.Loopback, Port);
            _listener.Start();
            _accepting = AcceptAsync(_listener);
        }

        public async ValueTask DisposeAsync() => await BreakAsync();

        private async Task AcceptAsync(TcpListener listener)
        {
            try
            {
                while (true)
                {
                    var incoming = await listener.AcceptTcpClientAsync();
                    var outgoing = new TcpClient();
                    _clients.Add(incoming);
                    _clients.Add(outgoing);
                    await outgoing.Client.ConnectAsync(_target);
                    _ = ForwardAsync(incoming, outgoing);
                    _ = ForwardAsync(outgoing, incoming);
                }
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
                // BreakAsync stopped the listener.
            }
        }

        private static async Task ForwardAsync(TcpClient from, TcpClient to)
        {
            try
            {
                await from.GetStream().CopyToAsync(to.GetStream());
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // Either side closed the connection.
            }
        }
    }
}
