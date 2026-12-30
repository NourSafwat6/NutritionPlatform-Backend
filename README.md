# Nutrition Platform API

## Database and tenant setup

See the [ERD](../docs/database/ERD.md) and [migration guide](../docs/database/Migration-Guide.md). Read [ADR 0002](../docs/architecture/decisions/0002-tenancy.md) for host configuration and enrollment. The operator command creates the clinic, an uninitialized account, owner membership, health conditions and default program atomically. No password or login workflow is provisioned.

For SQL isolation tests, set `$env:NUTRITION_TEST_ISOLATION = '1'` and run `dotnet test -c Release`. The test creates a unique NutritionIsolation_<GUID> database on localhost using Windows authentication, creates test tables and drops only that new database in a finally block. Requires local database creation privileges. NUTRITION_TEST_SQL separately enables the readiness test. Leave both unset for tests without SQL. On EF upgrades rerun the raw SQL and filter bypass tests as the query guard references two EF internal expression types.

Run commands from the backend directory with the .NET 10 SDK. No frontend changes or database creation are required for startup.

## Visual Studio 2022 (17.14)

Use File > Open > Folder and select backend. Open View > Terminal (Developer PowerShell). Confirm that `dotnet --version` prints 10.0.x. Use the commands below for builds, runs and tests. Stop the running API with Ctrl+C. Native IDE targeting of net10.0, including F5 and Test Explorer, requires a newer Visual Studio. See [Microsoft's SDK compatibility table](https://learn.microsoft.com/en-us/dotnet/core/porting/versioning-sdk-msbuild-vs). The .slnx is the CLI build entry point.

```powershell
dotnet --version
dotnet tool restore
dotnet restore
dotnet build --no-restore
dotnet test --no-build
dotnet run --project src/NutritionPlatform.Api --launch-profile https
```

Use a trusted ASP.NET Core development certificate for HTTPS. If needed, run `dotnet dev-certs https --trust` and review the local trust prompt.

- https://localhost:7194/health returns HTTP 200 when the process is live.
- https://localhost:7194/health/ready checks database connectivity. Missing or unreachable SQL returns 503. This does not verify schema or permissions.
- https://localhost:7194/swagger/index.html and /openapi/v1.json are Development-only.
- GET /api/tenant/branding returns 404 on bare localhost. Use a configured tenant subdomain for a provisioned clinic.

## Local configuration

Use a dedicated development database when provisioned. To check local Windows integrated connectivity only, set the following in the current PowerShell session. This example connects to an existing system catalog for a read-only probe. Never use it for migrations or business data.

```powershell
$env:NUTRITION_TEST_SQL = 'Server=localhost;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=6'
dotnet test --no-build
```

Without NUTRITION_TEST_SQL the SQL connectivity test skips. Set ConnectionStrings__Nutrition in the process environment or ConnectionStrings:Nutrition via API user secrets for the running application. Never commit credentials. TrustServerCertificate is for local development only. Production requires certificate validation and an explicit deployment host allowlist.

Set Cors__Origins__0 to the exact frontend origin (for example http://localhost:3000) to enable cross-origin requests. No origins are granted by default. Configure AllowedHosts for deployments. Avoid production credentials and clinical data during development.

See [authentication](../docs/authentication.md) for signing key setup, clinic URLs, demo credentials and recovery limitations. See [progress](../BACKEND_PROGRESS.md) for pending clinical workflows.
