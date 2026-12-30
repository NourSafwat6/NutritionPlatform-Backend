using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NutritionPlatform.Domain.Common;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Plans;
using NutritionPlatform.Domain.Tracking;
using NutritionPlatform.Domain.Scheduling;

namespace NutritionPlatform.Infrastructure.Persistence;

internal static class PlatformModel
{
    internal static void Configure(ModelBuilder model)
    {
        ConfigureDefaults(model);
        ConfigureAccounts(model);
        ConfigurePatients(model);
        ConfigureNutrition(model);
        ConfigurePlans(model);
        ConfigureTracking(model);
        ConfigureScheduling(model);
    }

    private static EntityTypeBuilder<T> Root<T>(ModelBuilder model, string table) where T : class, ITenantOwned
    {
        var entity = model.Entity<T>();
        entity.ToTable(table);
        entity.HasKey("TenantId", "Id");
        entity.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        return entity;
    }

    internal static void ConfigureDefaults(ModelBuilder model)
    {
        var healthCondition = Root<HealthCondition>(model, "HealthConditions");
        healthCondition.Property(x => x.Code).HasMaxLength(64);
        healthCondition.Property(x => x.Name).HasMaxLength(150);
        healthCondition.Property(x => x.GroupCode).HasMaxLength(64);
        healthCondition.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();

        var programDefinition = Root<ProgramDefinition>(model, "ProgramDefinitions");
        programDefinition.Property(x => x.Code).HasMaxLength(64);
        programDefinition.Property(x => x.Name).HasMaxLength(150);
        programDefinition.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        programDefinition.HasIndex(x => new { x.TenantId, x.IsDefault }).IsUnique().HasFilter("[IsDefault] = 1");
        programDefinition.ToTable(t => t.HasCheckConstraint("CK_ProgramDefinitions_Values",
            "[DurationMonths]>0 AND [TotalDays]>0 AND [BlockCount]>0 AND [DaysPerBlock]>0 AND ([DurationMonths]<>4 OR (ISNULL([TotalDays],0)=120 AND ISNULL([BlockCount],0)=10 AND ISNULL([DaysPerBlock],0)=12))"));
    }

    private static void ConfigureAccounts(ModelBuilder model)
    {
        var userSession = Root<UserSession>(model, "UserSessions");
        userSession.HasIndex(x => new { x.TenantId, x.UserId, x.FamilyId });
        userSession.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.UserId }).OnDelete(DeleteBehavior.Restrict);
        userSession.Property(x => x.RefreshTokenHash).HasMaxLength(128);
        userSession.Property(x => x.Device).HasMaxLength(256);
        userSession.HasOne<UserSession>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ReplacedById }).OnDelete(DeleteBehavior.Restrict);
        userSession.Property(x => x.Version).IsRowVersion();
        userSession.HasIndex(x => new { x.TenantId, x.RefreshTokenHash }).IsUnique();
        userSession.HasIndex(x => new { x.TenantId, x.UserId, x.RevokedAt });
        userSession.ToTable(t => t.HasCheckConstraint("CK_UserSessions_Values",
            "[ExpiresAt]>[IssuedAt]"));

        var passwordResetToken = Root<PasswordResetToken>(model, "PasswordResetTokens");
        passwordResetToken.Property(x => x.Version).IsRowVersion();
        passwordResetToken.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.UserId }).OnDelete(DeleteBehavior.Restrict);
        passwordResetToken.Property(x => x.TokenHash).HasMaxLength(128);
        passwordResetToken.HasIndex(x => new { x.TenantId, x.TokenHash }).IsUnique();
        passwordResetToken.ToTable(t => t.HasCheckConstraint("CK_PasswordResetTokens_Values",
            "[ExpiresAt]>[IssuedAt]"));

        var userSetting = Root<UserSetting>(model, "UserSettings");
        userSetting.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.UserId }).OnDelete(DeleteBehavior.Restrict);
        userSetting.Property(x => x.Language).HasMaxLength(16);
        userSetting.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();

        var auditLog = Root<AuditLog>(model, "AuditLogs");
        auditLog.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ActorId }).OnDelete(DeleteBehavior.Restrict);
        auditLog.Property(x => x.Action).HasMaxLength(128);
        auditLog.Property(x => x.EntityType).HasMaxLength(128);
        auditLog.Property(x => x.CorrelationId).HasMaxLength(128);
        auditLog.HasIndex(x => new { x.TenantId, x.OccurredAt });
        auditLog.HasIndex(x => new { x.TenantId, x.EntityType, x.EntityId });

        var privacyRequest = Root<PrivacyRequest>(model, "PrivacyRequests");
        privacyRequest.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.UserId }).OnDelete(DeleteBehavior.Restrict);
        privacyRequest.Property(x => x.Kind).HasMaxLength(32);
        privacyRequest.Property(x => x.Status).HasMaxLength(32);
        privacyRequest.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ReviewedById }).OnDelete(DeleteBehavior.Restrict);
        privacyRequest.HasIndex(x => new { x.TenantId, x.UserId, x.Status });
    }

    private static void ConfigurePatients(ModelBuilder model)
    {
        var patient = Root<Patient>(model, "Patients");
        patient.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.UserId }).OnDelete(DeleteBehavior.Restrict);
        patient.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.AssignedDoctorId }).OnDelete(DeleteBehavior.Restrict);
        patient.Property(x => x.FullName).HasMaxLength(200);
        patient.Property(x => x.PhoneNumber).HasMaxLength(20);
        patient.Property(x => x.HeightCm).HasPrecision(6, 2);
        patient.Property(x => x.InitialWeightKg).HasPrecision(6, 2);
        patient.Property(x => x.TargetWeightKg).HasPrecision(6, 2);
        patient.Property(x => x.Goal).HasMaxLength(100);
        patient.Property(x => x.TrackingStatus).HasMaxLength(16).HasDefaultValue("watch");
        patient.ToTable(t => t.HasCheckConstraint("CK_Patients_TrackingStatus",
            "[TrackingStatus] IN ('on-track','watch','late')"));
        patient.HasOne<PlanTemplate>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SelectedTemplateId }).OnDelete(DeleteBehavior.Restrict);
        patient.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CreatedByUserId }).OnDelete(DeleteBehavior.Restrict);
        patient.Property(x => x.Version).IsRowVersion();
        patient.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
        patient.HasIndex(x => new { x.TenantId, x.AssignedDoctorId, x.FullName });
        patient.HasIndex(x => new { x.TenantId, x.PhoneNumber });
        patient.ToTable(t => t.HasCheckConstraint("CK_Patients_Values",
            "[Gender] IN (1,2) AND [Age]>=0 AND [HeightCm]>0 AND [InitialWeightKg]>0 AND [TargetWeightKg]>0"));

        var patientCondition = Root<PatientCondition>(model, "PatientConditions");
        patientCondition.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        patientCondition.HasOne<HealthCondition>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ConditionId }).OnDelete(DeleteBehavior.Restrict);
        patientCondition.HasIndex(x => new { x.TenantId, x.PatientId, x.ConditionId }).IsUnique();

        var patientFoodPreference = Root<PatientFoodPreference>(model, "PatientFoodPreferences");
        patientFoodPreference.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        patientFoodPreference.HasOne<Food>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FoodId }).OnDelete(DeleteBehavior.Restrict);
        patientFoodPreference.HasIndex(x => new { x.TenantId, x.PatientId, x.FoodId }).IsUnique();

        var activationCode = Root<ActivationCode>(model, "ActivationCodes");
        activationCode.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        activationCode.Property(x => x.CodeHash).HasMaxLength(128);
        activationCode.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.IssuedByUserId }).OnDelete(DeleteBehavior.Restrict);
        activationCode.Property(x => x.RegistrationProofHash).HasMaxLength(128);
        activationCode.Property(x => x.Version).IsRowVersion();
        activationCode.HasIndex(x => new { x.TenantId, x.CodeHash }).IsUnique().HasFilter("[UsedAt] IS NULL AND [RevokedAt] IS NULL");
        activationCode.HasIndex(x => new { x.TenantId, x.PatientId }).IsUnique().HasFilter("[UsedAt] IS NULL AND [RevokedAt] IS NULL");
        activationCode.ToTable(t => t.HasCheckConstraint("CK_ActivationCodes_Values",
            "[ExpiresAt]=DATEADD(day,7,[IssuedAt]) AND ([UsedAt] IS NULL OR ([UsedAt]>=[IssuedAt] AND [UsedAt]<[ExpiresAt] AND [RevokedAt] IS NULL))"));

        var registrationRequest = Root<RegistrationRequest>(model, "RegistrationRequests");
        registrationRequest.Property(x => x.FullName).HasMaxLength(200);
        registrationRequest.Property(x => x.PhoneNumber).HasMaxLength(20);
        registrationRequest.Property(x => x.Source).HasMaxLength(128);
        registrationRequest.Property(x => x.Goal).HasMaxLength(100);
        registrationRequest.Property(x => x.Status).HasMaxLength(32);
        registrationRequest.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.AssignedDoctorId }).OnDelete(DeleteBehavior.Restrict);
        registrationRequest.HasIndex(x => new { x.TenantId, x.AssignedDoctorId, x.Status, x.CreatedAt });
        registrationRequest.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.DecidedById }).OnDelete(DeleteBehavior.Restrict);
        registrationRequest.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        registrationRequest.Property(x => x.Version).IsRowVersion();
        registrationRequest.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
        registrationRequest.HasIndex(x => new { x.TenantId, x.PatientId }).IsUnique();
    }

    private static void ConfigureNutrition(ModelBuilder model)
    {
        var foodCategory = Root<FoodCategory>(model, "FoodCategories");
        foodCategory.Property(x => x.Code).HasMaxLength(64);
        foodCategory.Property(x => x.Name).HasMaxLength(150);
        foodCategory.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();

        var food = Root<Food>(model, "Foods");
        food.HasOne<FoodCategory>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CategoryId }).OnDelete(DeleteBehavior.Restrict);
        food.Property(x => x.Code).HasMaxLength(100);
        food.Property(x => x.Name).HasMaxLength(200);
        food.Property(x => x.CaloriesPer100g).HasPrecision(10, 3);
        food.Property(x => x.ProteinPer100g).HasPrecision(10, 3);
        food.Property(x => x.CarbsPer100g).HasPrecision(10, 3);
        food.Property(x => x.FatPer100g).HasPrecision(10, 3);
        food.Property(x => x.ImageUrl).HasMaxLength(2048);
        food.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CreatedByUserId }).OnDelete(DeleteBehavior.Restrict);
        food.Property(x => x.Version).IsRowVersion();
        food.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        food.HasIndex(x => new { x.TenantId, x.Name });
        food.ToTable(t => t.HasCheckConstraint("CK_Foods_Values",
            "[CaloriesPer100g]>=0 AND [ProteinPer100g]>=0 AND [CarbsPer100g]>=0 AND [FatPer100g]>=0"));

        var planTemplate = Root<PlanTemplate>(model, "PlanTemplates");
        planTemplate.Property(x => x.Code).HasMaxLength(100);
        planTemplate.Property(x => x.Name).HasMaxLength(200);
        planTemplate.Property(x => x.Goal).HasMaxLength(100);
        planTemplate.Property(x => x.Status).HasMaxLength(32);
        planTemplate.Property(x => x.Calories).HasPrecision(10, 3);
        planTemplate.Property(x => x.Protein).HasPrecision(10, 3);
        planTemplate.Property(x => x.Carbs).HasPrecision(10, 3);
        planTemplate.Property(x => x.Fat).HasPrecision(10, 3);
        planTemplate.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CreatedById }).OnDelete(DeleteBehavior.Restrict);
        planTemplate.Property(x => x.Version).IsRowVersion();
        planTemplate.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        planTemplate.HasIndex(x => new { x.TenantId, x.Status, x.Goal });
        planTemplate.ToTable(t => t.HasCheckConstraint("CK_PlanTemplates_Values",
            "[Calories]>=0 AND [Protein]>=0 AND [Carbs]>=0 AND [Fat]>=0 AND [WaterCups]>=0"));

        var templateMeal = Root<TemplateMeal>(model, "TemplateMeals");
        templateMeal.HasOne<PlanTemplate>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.TemplateId }).OnDelete(DeleteBehavior.Restrict);
        templateMeal.Property(x => x.Title).HasMaxLength(200);
        templateMeal.Property(x => x.TimeLabel).HasMaxLength(64);
        templateMeal.Property(x => x.Calories).HasPrecision(10, 3);
        templateMeal.Property(x => x.ImageUrl).HasMaxLength(2048);
        templateMeal.HasIndex(x => new { x.TenantId, x.TemplateId, x.Position }).IsUnique();
        templateMeal.ToTable(t => t.HasCheckConstraint("CK_TemplateMeals_Values",
            "[Position]>0 AND [Calories]>=0"));

        var templateMealOption = Root<TemplateMealOption>(model, "TemplateMealOptions");
        templateMealOption.HasOne<TemplateMeal>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.TemplateMealId }).OnDelete(DeleteBehavior.Restrict);
        templateMealOption.Property(x => x.GramsLabel).HasMaxLength(256);
        templateMealOption.Property(x => x.ImageUrl).HasMaxLength(2048);
        templateMealOption.HasIndex(x => new { x.TenantId, x.TemplateMealId, x.Position }).IsUnique();
        templateMealOption.ToTable(t => t.HasCheckConstraint("CK_TemplateMealOptions_Values",
            "[Position]>0"));

        var templateIngredient = Root<TemplateIngredient>(model, "TemplateIngredients");
        templateIngredient.HasOne<TemplateMealOption>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.TemplateOptionId }).OnDelete(DeleteBehavior.Restrict);
        templateIngredient.HasOne<Food>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FoodId }).OnDelete(DeleteBehavior.Restrict);
        templateIngredient.Property(x => x.Grams).HasPrecision(10, 3);
        templateIngredient.ToTable(t => t.HasCheckConstraint("CK_TemplateIngredients_Values",
            "[Grams]>0"));
    }

    private static void ConfigurePlans(ModelBuilder model)
    {
        var nutritionPlan = Root<NutritionPlan>(model, "NutritionPlans");
        nutritionPlan.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        nutritionPlan.HasOne<ProgramDefinition>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProgramDefinitionId }).OnDelete(DeleteBehavior.Restrict);
        nutritionPlan.HasOne<PlanTemplate>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.TemplateId }).OnDelete(DeleteBehavior.Restrict);
        nutritionPlan.Property(x => x.Status).HasMaxLength(32);
        nutritionPlan.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ApprovedById }).OnDelete(DeleteBehavior.Restrict);
        nutritionPlan.Property(x => x.Calories).HasPrecision(10, 3);
        nutritionPlan.Property(x => x.Protein).HasPrecision(10, 3);
        nutritionPlan.Property(x => x.Carbs).HasPrecision(10, 3);
        nutritionPlan.Property(x => x.Fat).HasPrecision(10, 3);
        nutritionPlan.Property(x => x.Version).IsRowVersion();
        nutritionPlan.HasIndex(x => new { x.TenantId, x.PatientId, x.Status });
        nutritionPlan.ToTable(t => t.HasCheckConstraint("CK_NutritionPlans_Values",
            "[Calories]>=0 AND [Protein]>=0 AND [Carbs]>=0 AND [Fat]>=0 AND [WaterCups]>=0"));

        var planBlock = Root<PlanBlock>(model, "PlanBlocks");
        planBlock.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        planBlock.HasOne<NutritionPlan>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId, x.NutritionPlanId })
            .HasPrincipalKey(x => new { x.TenantId, x.PatientId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        planBlock.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.UnlockedByUserId }).OnDelete(DeleteBehavior.Restrict);
        planBlock.Property(x => x.Version).IsRowVersion();
        planBlock.HasIndex(x => new { x.TenantId, x.NutritionPlanId, x.BlockNumber }).IsUnique();
        planBlock.ToTable(t => t.HasCheckConstraint("CK_PlanBlocks_Values",
            "[BlockNumber]>0 AND [StartDay]>0 AND [EndDay]>=[StartDay] AND [EndDate]>=[StartDate]"));

        var planDay = Root<PlanDay>(model, "PlanDays");
        planDay.HasOne<PlanBlock>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.BlockId }).OnDelete(DeleteBehavior.Restrict);
        planDay.Property(x => x.ImageUrl).HasMaxLength(2048);
        planDay.HasIndex(x => new { x.TenantId, x.BlockId, x.DayNumber }).IsUnique();
        planDay.ToTable(t => t.HasCheckConstraint("CK_PlanDays_Values",
            "[DayNumber]>0"));

        var planMeal = Root<PlanMeal>(model, "PlanMeals");
        planMeal.HasOne<PlanDay>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PlanDayId }).OnDelete(DeleteBehavior.Restrict);
        planMeal.Property(x => x.Title).HasMaxLength(200);
        planMeal.Property(x => x.TimeLabel).HasMaxLength(64);
        planMeal.Property(x => x.Calories).HasPrecision(10, 3);
        planMeal.Property(x => x.ImageUrl).HasMaxLength(2048);
        planMeal.HasIndex(x => new { x.TenantId, x.PlanDayId, x.Position }).IsUnique();
        planMeal.ToTable(t => t.HasCheckConstraint("CK_PlanMeals_Values",
            "[Position]>0 AND [Calories]>=0"));

        var mealOption = Root<MealOption>(model, "MealOptions");
        mealOption.HasOne<PlanMeal>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.MealId }).OnDelete(DeleteBehavior.Restrict);
        mealOption.Property(x => x.GramsLabel).HasMaxLength(256);
        mealOption.Property(x => x.ImageUrl).HasMaxLength(2048);
        mealOption.HasIndex(x => new { x.TenantId, x.MealId, x.Position }).IsUnique();
        mealOption.ToTable(t => t.HasCheckConstraint("CK_MealOptions_Values",
            "[Position]>0"));

        var mealIngredient = Root<MealIngredient>(model, "MealIngredients");
        mealIngredient.HasOne<MealOption>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.OptionId }).OnDelete(DeleteBehavior.Restrict);
        mealIngredient.HasOne<Food>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FoodId }).OnDelete(DeleteBehavior.Restrict);
        mealIngredient.Property(x => x.Grams).HasPrecision(10, 3);
        mealIngredient.Property(x => x.FoodName).HasMaxLength(200);
        mealIngredient.Property(x => x.CaloriesPer100g).HasPrecision(10, 3);
        mealIngredient.Property(x => x.ProteinPer100g).HasPrecision(10, 3);
        mealIngredient.Property(x => x.CarbsPer100g).HasPrecision(10, 3);
        mealIngredient.Property(x => x.FatPer100g).HasPrecision(10, 3);
        mealIngredient.ToTable(t => t.HasCheckConstraint("CK_MealIngredients_Values",
            "[Grams]>0 AND [CaloriesPer100g]>=0 AND [ProteinPer100g]>=0 AND [CarbsPer100g]>=0 AND [FatPer100g]>=0"));

        var patientMealChoice = Root<PatientMealChoice>(model, "PatientMealChoices");
        patientMealChoice.HasOne<PlanMeal>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.MealId }).OnDelete(DeleteBehavior.Restrict);
        patientMealChoice.HasOne<MealOption>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.MealId, x.OptionId })
            .HasPrincipalKey(x => new { x.TenantId, x.MealId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        patientMealChoice.Property(x => x.Version).IsRowVersion();
        patientMealChoice.HasIndex(x => new { x.TenantId, x.MealId }).IsUnique();

        var planVersion = Root<PlanVersion>(model, "PlanVersions");
        planVersion.HasOne<NutritionPlan>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.NutritionPlanId }).OnDelete(DeleteBehavior.Restrict);
        planVersion.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CreatedById }).OnDelete(DeleteBehavior.Restrict);
        planVersion.HasIndex(x => new { x.TenantId, x.NutritionPlanId, x.Revision }).IsUnique();
        planVersion.ToTable(t => t.HasCheckConstraint("CK_PlanVersions_Values",
            "[Revision]>0 AND ISJSON([SnapshotJson])=1"));

        var generation = Root<AIPlanGeneration>(model, "AIPlanGenerations");
        generation.HasOne<NutritionPlan>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.NutritionPlanId }).OnDelete(DeleteBehavior.Restrict);
        generation.HasOne<PlanBlock>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.NutritionPlanId, x.BlockId })
            .HasPrincipalKey(x => new { x.TenantId, x.NutritionPlanId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        generation.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.RequestedById }).OnDelete(DeleteBehavior.Restrict);
        generation.Property(x => x.Status).HasMaxLength(32);
        generation.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ReviewedById }).OnDelete(DeleteBehavior.Restrict);
        generation.HasIndex(x => new { x.TenantId, x.NutritionPlanId, x.Status });
        generation.ToTable(t => t.HasCheckConstraint("CK_AIPlanGenerations_Values",
            "ISJSON([DraftJson])=1"));
    }

    private static void ConfigureTracking(ModelBuilder model)
    {
        var foodLog = Root<FoodLog>(model, "FoodLogs");
        foodLog.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        foodLog.HasOne<Food>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FoodId }).OnDelete(DeleteBehavior.Restrict);
        foodLog.Property(x => x.FoodName).HasMaxLength(200);
        foodLog.Property(x => x.MealSlot).HasMaxLength(128);
        foodLog.Property(x => x.Grams).HasPrecision(10, 3);
        foodLog.Property(x => x.Calories).HasPrecision(10, 3);
        foodLog.Property(x => x.Protein).HasPrecision(10, 3);
        foodLog.Property(x => x.Carbs).HasPrecision(10, 3);
        foodLog.Property(x => x.Fat).HasPrecision(10, 3);
        foodLog.HasIndex(x => new { x.TenantId, x.PatientId, x.LogDate });
        foodLog.ToTable(t => t.HasCheckConstraint("CK_FoodLogs_Values",
            "[Grams]>0 AND [Calories]>=0 AND [Protein]>=0 AND [Carbs]>=0 AND [Fat]>=0"));

        var waterLog = Root<WaterLog>(model, "WaterLogs");
        waterLog.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        waterLog.Property(x => x.Version).IsRowVersion();
        waterLog.HasIndex(x => new { x.TenantId, x.PatientId, x.LogDate }).IsUnique();
        waterLog.ToTable(t => t.HasCheckConstraint("CK_WaterLogs_Values",
            "[Cups]>=0"));

        var followUp = Root<FollowUp>(model, "FollowUps");
        followUp.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        followUp.HasOne<PlanBlock>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId, x.BlockId })
            .HasPrincipalKey(x => new { x.TenantId, x.PatientId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        followUp.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.DoctorId }).OnDelete(DeleteBehavior.Restrict);
        followUp.Property(x => x.Title).HasMaxLength(200);
        followUp.HasIndex(x => new { x.TenantId, x.PatientId, x.VisitDate });
        followUp.ToTable(t => t.HasCheckConstraint("CK_FollowUps_Values",
            "LEN(TRIM([Note]))>0"));

        var measurement = Root<Measurement>(model, "Measurements");
        measurement.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        measurement.HasOne<FollowUp>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId, x.FollowUpId })
            .HasPrincipalKey(x => new { x.TenantId, x.PatientId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        measurement.Property(x => x.Kind).HasMaxLength(64);
        measurement.Property(x => x.Value).HasPrecision(10, 3);
        measurement.Property(x => x.Unit).HasMaxLength(32);
        measurement.HasIndex(x => new { x.TenantId, x.PatientId, x.Kind, x.MeasuredAt });
        measurement.ToTable(t => t.HasCheckConstraint("CK_Measurements_Values",
            "[Value]>0"));
    }

    private static void ConfigureScheduling(ModelBuilder model)
    {
        var appointment = Root<Appointment>(model, "Appointments");
        appointment.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        appointment.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.DoctorId }).OnDelete(DeleteBehavior.Restrict);
        appointment.Property(x => x.Title).HasMaxLength(200);
        appointment.Property(x => x.Place).HasMaxLength(256);
        appointment.Property(x => x.Status).HasMaxLength(32);
        appointment.Property(x => x.Version).IsRowVersion();
        appointment.HasIndex(x => new { x.TenantId, x.PatientId, x.StartsAt });
        appointment.HasIndex(x => new { x.TenantId, x.DoctorId, x.StartsAt });

        var rescheduleRequest = Root<RescheduleRequest>(model, "RescheduleRequests");
        rescheduleRequest.HasOne<Appointment>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.AppointmentId }).OnDelete(DeleteBehavior.Restrict);
        rescheduleRequest.HasOne<TenantMembership>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.RequestedById }).OnDelete(DeleteBehavior.Restrict);
        rescheduleRequest.Property(x => x.Status).HasMaxLength(32);

        var notification = Root<Notification>(model, "Notifications");
        notification.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        notification.Property(x => x.Kind).HasMaxLength(64);
        notification.Property(x => x.Title).HasMaxLength(200);
        notification.HasIndex(x => new { x.TenantId, x.PatientId, x.ReadAt, x.CreatedAt });

        var subscriptionPackage = Root<SubscriptionPackage>(model, "SubscriptionPackages");
        subscriptionPackage.Property(x => x.Name).HasMaxLength(200);
        subscriptionPackage.Property(x => x.Price).HasPrecision(18, 2);
        subscriptionPackage.Property(x => x.Currency).HasMaxLength(3);
        subscriptionPackage.Property(x => x.DurationUnit).HasMaxLength(32);
        subscriptionPackage.ToTable(t => t.HasCheckConstraint("CK_SubscriptionPackages_Values",
            "[Price]>=0 AND [DurationValue]>0"));

        var patientSubscription = Root<PatientSubscription>(model, "PatientSubscriptions");
        patientSubscription.HasOne<Patient>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PatientId }).OnDelete(DeleteBehavior.Restrict);
        patientSubscription.HasOne<SubscriptionPackage>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PackageId }).OnDelete(DeleteBehavior.Restrict);
        patientSubscription.Property(x => x.Status).HasMaxLength(32);
        patientSubscription.Property(x => x.Price).HasPrecision(18, 2);
        patientSubscription.Property(x => x.Currency).HasMaxLength(3);
        patientSubscription.HasIndex(x => new { x.TenantId, x.PatientId, x.StartDate });
        patientSubscription.ToTable(t => t.HasCheckConstraint("CK_PatientSubscriptions_Values",
            "[EndDate]>=[StartDate] AND [Price]>=0"));
    }
}
