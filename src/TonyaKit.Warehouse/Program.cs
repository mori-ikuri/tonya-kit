using TonyaKit.Application;
using TonyaKit.Infrastructure;
using TonyaKit.Warehouse.Components;
using TonyaKit.Web.Shared;

var builder = WebApplication.CreateBuilder(args);
var profile = AppProfile.Warehouse;

builder.Services.AddTonyaKitApplication();
builder.Services.AddTonyaKitInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddTonyaKitSignIn(profile.SignInCookieName, AppRoutes.Login, AppRoutes.AccessDenied);
builder.Services.AddTonyaKitWeb(profile);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

app.UseTonyaKitWeb();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(AppProfile).Assembly);
app.MapTonyaKitSignOut();

app.Run();
