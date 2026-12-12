using System.Threading.RateLimiting;
using CohBoardGame.Server;
using Microsoft.Extensions.Options;

// The relay for games played over the internet (docs/MULTIPLAYER.md): a store of each game's entries that both players
// read and write in turn. It knows nothing of the game's rules and trusts its players.
var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<RelayOptions>(builder.Configuration.GetSection("Relay"));
builder.Services.AddSingleton<GameStore>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<GameStore>());
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNameCaseInsensitive = true);

// The viewer is a static site on another domain: browsers ask before each POST and before sending the player header.
// No cookies cross over (the player id travels in the header), so credentials stay off.
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
{
    var origins = builder.Configuration.GetSection("Relay:AllowedOrigins").Get<string[]>() ?? [];
    if (origins.Length == 0 || origins.Contains("*"))
        policy.AllowAnyOrigin();
    else
        policy.WithOrigins(origins);
    policy.WithMethods("GET", "POST").WithHeaders("Content-Type", RelayEndpoints.PlayerHeader).SetPreflightMaxAge(TimeSpan.FromDays(1));
}));

// Games and replays are kept forever: a few new ones a minute per address is plenty for people.
builder.Services.AddRateLimiter(limits =>
{
    limits.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limits.AddPolicy("create", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
app.UseCors();
app.UseRateLimiter();
app.MapRelay();
app.Logger.LogInformation("Relay keeps games in {Path}", Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath,
    app.Services.GetRequiredService<IOptions<RelayOptions>>().Value.StoragePath)));
app.Run();
