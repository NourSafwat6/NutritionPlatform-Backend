using NutritionPlatform.Infrastructure;
using NutritionPlatform.Api.Authentication;
using Microsoft.OpenApi;
using NutritionPlatform.Api.Tenancy;

if (args is ["provision-tenant"])
{
    Environment.ExitCode = await ProvisionCommand.RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
if (args is ["seed-local-demo"])
{
    if (!builder.Environment.IsDevelopment() || !Console.IsInputRedirected)
        throw new InvalidOperationException("Local Development with redirected input required.");
    var credentials = await System.Text.Json.JsonSerializer.DeserializeAsync<Dictionary<string, string>>(Console.OpenStandardInput());
    await NutritionPlatform.Infrastructure.Authentication.DemoEnrollment.RunAsync(
        builder.Configuration.GetConnectionString("Nutrition")!, new AccountPasswords(), credentials!);
    return;
}
var services = builder.Services;
services.AddControllers();
services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Components ??= new OpenApiComponents();
    document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
    document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
    };
    document.Security = [new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    }];
    return Task.CompletedTask;
}));
services.AddAccounts(builder.Configuration);
services.AddDataProtection();
services.AddSingleton<NutritionPlatform.Application.Reception.ICodeVault, CodeVault>();
services.AddInfrastructure(builder.Configuration.GetConnectionString("Nutrition"));
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
if (origins.Any(o => o.Contains('*') || !Uri.TryCreate(o, UriKind.Absolute, out var uri)
    || (uri.Scheme != "https" && !(uri.IsLoopback && uri.Scheme == "http"))
    || uri.GetLeftPart(UriPartial.Authority) != o))
    throw new InvalidOperationException("Configure explicit CORS origins.");
services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (origins.Length > 0)
        policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

var app = builder.Build();
Console.WriteLine($"Environment: {app.Environment.EnvironmentName}");
app.UseExceptionHandler(handler => handler.Run(async context =>
{
    context.Response.StatusCode = 500;
    await context.Response.WriteAsJsonAsync(new { error = "internal_error" });
}));
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.UseRouting();
app.UseCors();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    var request = context.Request;
    if ((request.Path.StartsWithSegments("/api/auth") || request.Path.StartsWithSegments("/api/secretary")
        || request.Path.StartsWithSegments("/api/secretaries") || request.Path.StartsWithSegments("/api/doctor")
        || request.Path.StartsWithSegments("/api/patients") || request.Path.StartsWithSegments("/api/foods"))
        && !HttpMethods.IsGet(request.Method))
    {
        var origin = request.Headers.Origin.ToString();
        var sameOrigin = string.Equals(origin, "https://" + request.Host, StringComparison.OrdinalIgnoreCase);
        if (!request.IsHttps || (origin.Length > 0 && !sameOrigin &&
            (!origins.Contains(origin, StringComparer.OrdinalIgnoreCase) || request.Headers["X-Requested-With"] != "NutritionPlatform"))
            || (origin.Length == 0 && request.Headers.ContainsKey("Sec-Fetch-Site")
                && request.Headers["Sec-Fetch-Site"] != "same-origin"))
        {
            context.Response.StatusCode = 403;
            return;
        }
    }
    await next();
});
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.RoutePrefix = "swagger";
        options.SwaggerEndpoint("/openapi/v1.json", "Nutrition Platform v1");
    });
}
app.UseAuthentication();
app.UseMiddleware<TenantMiddleware>();
app.Use(AuthSetup.CheckSession);
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program { }
