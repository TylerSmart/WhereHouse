using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace App.Client.E2ETests;

public sealed class PlaywrightServerFixture : IAsyncDisposable
{
    private readonly Lock _logLock = new();
    private readonly List<string> _serverLogs = [];
    private readonly string _databaseName = "E2E_Test_" + Guid.NewGuid().ToString("N");
    private readonly string _storageRoot = Path.Combine(
        Path.GetTempPath(),
        $"WhereHouse_E2E_Storage_{Guid.NewGuid():N}"
    );
    private E2EWebApplicationFactory? _factory;
    private HttpClient? _testClient;
    private WebApplication? _kestrelApp;

    public string ServerUrl { get; private set; } = string.Empty;

    public IServiceProvider Services =>
        _factory?.Services
        ?? throw new InvalidOperationException("E2E server factory is not initialized.");

    public static Task<PlaywrightServerFixture> StartAsync() => StartAsync(extraArguments: null);

    public static async Task<PlaywrightServerFixture> StartAsync(
        IReadOnlyList<string>? extraArguments
    )
    {
        var fixture = new PlaywrightServerFixture();
        await fixture.InitializeAsync(extraArguments);
        return fixture;
    }

    public int GetLogCursor()
    {
        lock (_logLock)
        {
            return _serverLogs.Count;
        }
    }

    public IReadOnlyList<string> GetLogsSince(int cursor)
    {
        lock (_logLock)
        {
            var safeCursor = Math.Clamp(cursor, 0, _serverLogs.Count);
            return _serverLogs.Skip(safeCursor).ToList();
        }
    }

    internal void AppendLog(string stream, string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        lock (_logLock)
        {
            _serverLogs.Add($"[{DateTime.UtcNow:O}] [{stream}] {line}");
        }
    }

    private async Task InitializeAsync(IReadOnlyList<string>? extraArguments = null)
    {
        Directory.CreateDirectory(_storageRoot);

        var solutionDir = FindSolutionRoot();
        var webRootPath = Path.Combine(solutionDir, "Client", "dist", "App.Client", "browser");

        if (!File.Exists(Path.Combine(webRootPath, "index.html")))
        {
            throw new FileNotFoundException(
                $"index.html not found at '{webRootPath}'. Run 'npm run build:production' in Client/ first."
            );
        }

        _factory = new E2EWebApplicationFactory(
            _databaseName,
            _storageRoot,
            webRootPath,
            this,
            extraArguments
        );
        _testClient = _factory.CreateClient();

        var kestrelBuilder = WebApplication.CreateBuilder();
        kestrelBuilder.WebHost.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        kestrelBuilder.Logging.ClearProviders();
        _kestrelApp = kestrelBuilder.Build();

        var client = _testClient;
        _kestrelApp.Run(async ctx =>
        {
            var targetUri = new Uri(
                client.BaseAddress!,
                ctx.Request.Path + ctx.Request.QueryString
            );
            using var req = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), targetUri);

            foreach (var h in ctx.Request.Headers)
            {
                if (h.Key.StartsWith(':'))
                    continue;
                if (h.Key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                    continue;
                req.Headers.TryAddWithoutValidation(h.Key, h.Value.ToArray());
            }

            if (ctx.Request.ContentLength > 0 || !string.IsNullOrEmpty(ctx.Request.ContentType))
            {
                req.Content = new StreamContent(ctx.Request.Body);
                if (!string.IsNullOrEmpty(ctx.Request.ContentType))
                {
                    req.Content.Headers.TryAddWithoutValidation(
                        "Content-Type",
                        ctx.Request.ContentType
                    );
                }
            }

            using var resp = await client.SendAsync(
                req,
                HttpCompletionOption.ResponseHeadersRead,
                ctx.RequestAborted
            );
            ctx.Response.StatusCode = (int)resp.StatusCode;

            foreach (var h in resp.Headers)
            {
                if (h.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                    continue;
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            }

            foreach (var h in resp.Content.Headers)
            {
                if (h.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                    continue;
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            }

            await resp.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        });

        await _kestrelApp.StartAsync();
        ServerUrl = _kestrelApp.Urls.First();
    }

    public static string FindSolutionRoot()
    {
        var current = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(current))
        {
            if (
                Directory.GetFiles(current, "*.sln*").Length > 0
                || Directory.Exists(Path.Combine(current, ".git"))
            )
            {
                return current;
            }
            current = Directory.GetParent(current)?.FullName;
        }

        throw new DirectoryNotFoundException(
            "Solution root could not be located from AppContext.BaseDirectory."
        );
    }

    public async ValueTask DisposeAsync()
    {
        if (_kestrelApp is not null)
        {
            try
            {
                await _kestrelApp.DisposeAsync();
            }
            catch
            {
                // Best-effort cleanup
            }
            finally
            {
                _kestrelApp = null;
            }
        }

        _testClient?.Dispose();
        _testClient = null;

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
            _factory = null;
        }

        if (Directory.Exists(_storageRoot))
        {
            try
            {
                Directory.Delete(_storageRoot, recursive: true);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private sealed class E2EWebApplicationFactory(
        string databaseName,
        string storageRoot,
        string webRootPath,
        PlaywrightServerFixture owner,
        IReadOnlyList<string>? extraArguments
    ) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseWebRoot(webRootPath);

            builder.UseSetting("UseInMemoryDatabase", "true");
            builder.UseSetting("InMemoryDatabaseName", databaseName);
            builder.UseSetting(
                "Authentication:Jwt:Secret",
                "super-secret-key-that-is-at-least-32-bytes-long-for-tests"
            );
            builder.UseSetting("Authentication:Jwt:Issuer", "WhereHouse");
            builder.UseSetting("Authentication:Jwt:Audience", "WhereHouse");
            builder.UseSetting("Authentication:Registration:Mode", "Open");
            builder.UseSetting("Authentication:Registration:GrantAdminOnOpenRegistration", "true");
            builder.UseSetting("RateLimiting:AuthPermitLimit", "1000");
            builder.UseSetting("RateLimiting:AuthReadPermitLimit", "1000");
            builder.UseSetting("RateLimiting:SensitiveWritePermitLimit", "1000");
            builder.UseSetting("RateLimiting:GlobalApiPermitLimit", "5000");
            builder.UseSetting("Authentication:Oidc:Enabled", "false");
            builder.UseSetting("FileStorage:RootPath", storageRoot);
            builder.UseSetting("Storage:UploadsPath", storageRoot);
            builder.UseSetting("BarcodeLookup:EnableExternalLookup", "false");
            builder.UseSetting("AiVision:Provider", "Disabled");

            if (extraArguments is { Count: > 0 })
            {
                foreach (var arg in extraArguments)
                {
                    var cleaned = arg.TrimStart('-');
                    var eqIndex = cleaned.IndexOf('=');
                    if (eqIndex > 0)
                    {
                        var key = cleaned[..eqIndex];
                        var value = cleaned[(eqIndex + 1)..].Trim('"');
                        builder.UseSetting(key, value);
                    }
                }
            }

            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(new FixtureLoggerProvider(owner));
            });
        }
    }

    private sealed class FixtureLoggerProvider(PlaywrightServerFixture owner) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new FixtureLogger(owner, categoryName);

        public void Dispose() { }
    }

    private sealed class FixtureLogger(PlaywrightServerFixture owner, string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (!IsEnabled(logLevel))
                return;

            var message = formatter(state, exception);
            if (exception is not null)
            {
                message = $"{message} {exception}";
            }

            owner.AppendLog($"{logLevel}:{categoryName}", message);
        }
    }
}
