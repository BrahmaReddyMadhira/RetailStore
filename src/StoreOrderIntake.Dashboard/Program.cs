using StoreOrderIntake.Dashboard.Components;
using StoreOrderIntake.Dashboard.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddHttpClient<CapacityApiClient>(client =>
{
    var baseUrl = builder.Configuration["OrderIntakeApi:BaseUrl"]
        ?? throw new InvalidOperationException("OrderIntakeApi:BaseUrl must be configured.");
    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
