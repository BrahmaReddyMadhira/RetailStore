using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Application.Abstractions;
using StoreOrderIntake.Application.Services;
using StoreOrderIntake.Api;
using StoreOrderIntake.Infrastructure;
using StoreOrderIntake.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ICapacityResolver, CapacityResolver>();
builder.Services.AddScoped<ICarrierRuleEngine, CarrierRuleEngine>();
builder.Services.AddScoped<IOrderDecisionEngine, OrderDecisionEngine>();
builder.Services.AddScoped<IOrderIntakeService, OrderIntakeService>();
builder.Services.AddStoreOrderInfrastructure(builder.Configuration);

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<StoreOrderDbContext>();
    await dbContext.Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapOrderEndpoints();
app.Run();

public partial class Program { }
