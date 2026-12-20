var builder = WebApplication.CreateBuilder(args);

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    service = "VyshMarket Gateway",
    orders = "/api/orders",
    payments = "/api/payments"
}));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapReverseProxy();
app.Run();
