using Microsoft.EntityFrameworkCore;
using VyshMarket.Messaging;
using VyshMarket.Payments.Data;
using VyshMarket.Payments.Messaging;
using VyshMarket.Payments.Payments;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Database")
    ?? throw new InvalidOperationException("ConnectionStrings:Database is required.");

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddDbContext<PaymentsDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<PaymentRequestProcessor>();
builder.Services.AddSingleton<IMessagePublisher, RabbitMqPublisher>();
builder.Services.AddSingleton<IQueueHandler, PaymentRequestedHandler>();
builder.Services.AddHostedService<OutboxDispatcher<PaymentsDbContext>>();
builder.Services.AddHostedService<RabbitConsumer>();

var app = builder.Build();

await DatabaseBootstrap.EnsureCreatedAsync<PaymentsDbContext>(app.Services);

app.UseSwagger();
app.UseSwaggerUI();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapPaymentEndpoints();
app.Run();
