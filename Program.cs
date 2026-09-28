using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// .NET 8 has no built-in AddOpenApi (that arrives in .NET 9); Swashbuckle is the .NET 8 template's way.
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// TLS terminates at the Container Apps ingress, so the app only ever sees plain
// HTTP. Without this, redirects and the auth cookies for FR-002 misbehave.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // The ingress front end is not a known network; the app is only reachable through it.
    // KnownNetworks is the .NET 8 name; .NET 10 renames it to KnownIPNetworks (ASPDEPR005).
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// The only top-level endpoint: unauthenticated, and what the platform probes hit.
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();
