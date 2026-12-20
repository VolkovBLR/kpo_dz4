using Microsoft.EntityFrameworkCore;
using VyshMarket.Messaging;
using VyshMarket.Orders.Data;
using VyshMarket.Orders.Messaging;
using VyshMarket.Orders.Orders;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Database")
    ?? throw new InvalidOperationException("ConnectionStrings:Database is required.");

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddDbContext<OrdersDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<OrderService>();
builder.Services.AddSingleton<IMessagePublisher, RabbitMqPublisher>();
builder.Services.AddSingleton<IQueueHandler, PaymentResultHandler>();
builder.Services.AddHostedService<OutboxDispatcher<OrdersDbContext>>();
builder.Services.AddHostedService<RabbitConsumer>();

var app = builder.Build();

await DatabaseBootstrap.EnsureCreatedAsync<OrdersDbContext>(app.Services);

app.UseSwagger();
app.UseSwaggerUI();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapOrderEndpoints();
app.Run();
