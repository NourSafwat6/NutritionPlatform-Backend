using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NutritionPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PatientManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AssignedDoctorId",
                table: "RegistrationRequests",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrackingStatus",
                table: "Patients",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "watch");

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationRequests_TenantId_AssignedDoctorId_Status_CreatedAt",
                table: "RegistrationRequests",
                columns: new[] { "TenantId", "AssignedDoctorId", "Status", "CreatedAt" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Patients_TrackingStatus",
                table: "Patients",
                sql: "[TrackingStatus] IN ('on-track','watch','late')");

            migrationBuilder.AddForeignKey(
                name: "FK_RegistrationRequests_TenantMemberships_TenantId_AssignedDoctorId",
                table: "RegistrationRequests",
                columns: new[] { "TenantId", "AssignedDoctorId" },
                principalTable: "TenantMemberships",
                principalColumns: new[] { "TenantId", "UserId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RegistrationRequests_TenantMemberships_TenantId_AssignedDoctorId",
                table: "RegistrationRequests");

            migrationBuilder.DropIndex(
                name: "IX_RegistrationRequests_TenantId_AssignedDoctorId_Status_CreatedAt",
                table: "RegistrationRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Patients_TrackingStatus",
                table: "Patients");

            migrationBuilder.DropColumn(
                name: "AssignedDoctorId",
                table: "RegistrationRequests");

            migrationBuilder.DropColumn(
                name: "TrackingStatus",
                table: "Patients");
        }
    }
}
