using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using CohBoardGame.Viewer;
using CohBoardGame.Viewer.Online;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
// The relay for games over the internet (wwwroot/appsettings.json, "Relay"); games on one device never contact it.
builder.Services.AddSingleton(new RelaySettings { Url = builder.Configuration["Relay"] is { Length: > 0 } url ? url : RelaySettings.DefaultUrl });

await builder.Build().RunAsync();
