using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Infrastructure.Persistence;
using NutritionPlatform.Infrastructure.Tenancy;

namespace NutritionPlatform.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string? connection)
    {
        services.AddScoped<TenantContext>();
        services.AddScoped<NutritionPlatform.Application.Plans.IPlans, Plans.PlanService>();
        services.AddScoped<NutritionPlatform.Application.Templates.ITemplates, Templates.TemplateLibrary>();
        services.AddScoped<NutritionPlatform.Application.Foods.IFoodLibrary, Foods.FoodLibrary>();
        services.AddScoped<NutritionPlatform.Application.Patients.IPatientManagement, Patients.PatientManagement>();
        services.AddScoped<NutritionPlatform.Application.Reception.IReception, Reception.ReceptionService>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<Catalog>(options => options.UseSqlServer(connection));
        services.AddScoped<ITenantDirectory, TenantDirectory>();
        services.AddScoped<NutritionPlatform.Application.Authentication.IAccountService, Authentication.AccountService>();
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connection));
        return services;
    }

}
