using System.Security.Cryptography;
using System.Text.RegularExpressions;
using GrumPlates.Core.Features.Accounts.Contracts;
using GrumPlates.Test.TestSupport.Integration;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using ApplicationUser = GrumPlates.Features.Accounts.Identity.ApplicationUser;

namespace GrumPlates.Test.TestSupport.Accounts;

internal sealed class RealCookieAccountFixture : IAsyncDisposable
{
    public string KeyEncryptionCertificatePath => _keyEncryptionCertificatePath ?? Factory.KeyEncryptionCertificatePath;
    public AccountTestClock Clock { get; }
    public WebAppFactory Factory { get; }
    private readonly string? _keyEncryptionCertificatePath;

    public RealCookieAccountFixture(
        IReadOnlyDictionary<string, string?>? configurationOverrides = null,
        Action<IServiceCollection>? configureTestServices = null,
        string? appName = null,
        string? postgresConnectionString = null,
        AccountTestClock? clock = null,
        string? redisConnectionString = null,
        bool runMigrationsAtStartup = true,
        string? keyEncryptionCertificatePath = null)
    {
        Clock = clock ?? new AccountTestClock();
        _keyEncryptionCertificatePath = keyEncryptionCertificatePath;

        var accountConfiguration = new Dictionary<string, string?>
        {
            ["Accounts:RegistrationEnabled"] = "false",
            ["Accounts:AdminSeed:Enabled"] = "false",
            ["Accounts:Email:Host"] = ""
        };
        if (keyEncryptionCertificatePath is not null)
        {
            // A caller-supplied certificate reuses another fixture's key ring; the caller
            // overrides the password when its certificate uses a different one.
            accountConfiguration["DataProtection:KeyEncryptionCertificatePath"] = keyEncryptionCertificatePath;
            accountConfiguration["DataProtection:KeyEncryptionCertificatePassword"] = TestKeyEncryptionCertificate.Password;
        }
        if (configurationOverrides is not null)
        {
            foreach (var (key, value) in configurationOverrides)
            {
                accountConfiguration[key] = value;
            }
        }

        Factory = new WebAppFactory(new WebAppFactoryOptions
        {
            UseRealIdentityCookies = true,
            InitializeDatabaseRespawner = false,
            AppName = appName ?? $"account-cookies-{Guid.NewGuid():N}",
            PostgresConnectionString = postgresConnectionString,
            RedisConnectionString = redisConnectionString,
            RunMigrationsAtStartup = runMigrationsAtStartup,
            EnvironmentName = "Testing",
            ConfigurationOverrides = accountConfiguration,
            ConfigureTestServices = services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.PostConfigure<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme, options => options.TimeProvider = Clock);
                services.Configure<SecurityStampValidatorOptions>(options => options.TimeProvider = Clock);
                configureTestServices?.Invoke(services);
            }
        });
    }

    public Task InitializeAsync() => Factory.InitializeAsync().AsTask();

    public HttpClient CreateClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    public async Task<(string Id, string Email, string Password)> CreateUserAsync(bool confirmed = true)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{Guid.NewGuid():N}@example.test";
        var password = RandomNumberGenerator.GetHexString(48);
        var user = new ApplicationUser { Email = email, UserName = email, EmailConfirmed = confirmed };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded) throw new InvalidOperationException("Generated fixture account could not be created.");
        return (user.Id, email, password);
    }

    public static async Task<AccountSession> ReadSessionAsync(HttpClient client) =>
        await client.GetFromJsonAsync<AccountSession>("/api/auth/session")
        ?? throw new InvalidOperationException("Fixture session response was missing.");

    public static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password, bool rememberMe = false)
    {
        var session = await ReadSessionAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email, password, rememberMe })
        };
        request.Headers.Add("X-CSRF-TOKEN", session.CsrfToken);
        return await client.SendAsync(request);
    }

    public static async Task LogoutAsync(HttpClient client)
    {
        var session = await ReadSessionAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("X-CSRF-TOKEN", session.CsrfToken);
        request.Headers.Add("X-Expected-User", session.User?.Id);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        if ((await ReadSessionAsync(client)).User is not null) throw new InvalidOperationException("Fixture logout left a session.");
    }

    /// <summary>Opens the page and posts one of its named forms, like a browser without JavaScript.</summary>
    public static async Task<HttpResponseMessage> SubmitFormAsync(
        HttpClient client, string path, string formName, params (string Name, string Value)[] values)
    {
        using var page = await client.GetAsync(path);
        page.EnsureSuccessStatusCode();
        var fields = ReadHiddenInputs(await page.Content.ReadAsStringAsync());
        fields["_handler"] = formName;
        foreach (var (name, value) in values) fields[name] = value;
        return await client.PostAsync(path, new FormUrlEncodedContent(fields));
    }

    public static Dictionary<string, string> ReadHiddenInputs(string html)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match input in Regex.Matches(html, "<input\\b[^>]*\\btype=\"hidden\"[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var name = Regex.Match(input.Value, "\\bname=\"([^\"]*)\"", RegexOptions.IgnoreCase);
            var value = Regex.Match(input.Value, "\\bvalue=\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (name.Success)
            {
                fields[WebUtility.HtmlDecode(name.Groups[1].Value)] = value.Success
                    ? WebUtility.HtmlDecode(value.Groups[1].Value)
                    : "";
            }
        }
        return fields;
    }

    public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
}

internal sealed class AccountTestClock : TimeProvider
{
    private DateTimeOffset _utcNow = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    public override DateTimeOffset GetUtcNow() => _utcNow;
    public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
}
