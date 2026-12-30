# Development only. Inserts missing frontend demo options into the two synthetic clinics.
$ErrorActionPreference = 'Stop'
$source = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot '../../lib/food-library.ts')
$categories = foreach ($m in [regex]::Matches($source, "id: '([^']+)', label: '([^']+)'")) {
    @{code=$m.Groups[1].Value; name=$m.Groups[2].Value}
}
$foods = foreach ($m in [regex]::Matches($source, "id: '([^']+)', name: '([^']+)', category: '([^']+)', kcal: ([\d.]+), protein: ([\d.]+), carbs: ([\d.]+), fat: ([\d.]+)")) {
    $g=$m.Groups
    @{code=$g[1].Value; name=$g[2].Value; category=$g[3].Value; kcal=$g[4].Value; protein=$g[5].Value; carbs=$g[6].Value; fat=$g[7].Value}
}
if ($categories.Count -ne 9 -or $foods.Count -ne 95) { throw 'Review demo library before importing' }
$db = [System.Data.SqlClient.SqlConnection]::new('Server=localhost;Database=NutritionPlatformDb;Integrated Security=True;Encrypt=True;TrustServerCertificate=True')
try {
    $db.Open()
    $command=$db.CreateCommand()
    $command.CommandText=@"
SET XACT_ABORT ON;
BEGIN TRANSACTION;
SELECT t.TenantId, m.UserId INTO #demo
FROM dbo.Tenants t JOIN dbo.TenantMemberships m ON m.TenantId=t.TenantId
WHERE t.Slug IN ('demo-a','demo-b') AND t.DisplayName=t.Slug AND t.ClinicName=t.Slug
AND m.IsTenantOwner=1 AND m.Role=1 AND m.NormalizedUsername='DOCTOR'
AND EXISTS (SELECT 1 FROM dbo.Patients p WHERE p.TenantId=t.TenantId AND p.FullName='Synthetic Patient' AND p.PhoneNumber='00000000000');
IF (SELECT COUNT(*) FROM #demo)<>2 THROW 51000, 'Expected two seeded demo clinics', 1;
INSERT dbo.FoodCategories (TenantId,Id,Code,Name)
SELECT d.TenantId,NEWID(),c.code,c.name FROM #demo d
CROSS JOIN OPENJSON(@categories) WITH (code nvarchar(64), name nvarchar(150)) c
WHERE NOT EXISTS (SELECT 1 FROM dbo.FoodCategories x WHERE x.TenantId=d.TenantId AND x.Code=c.code);
INSERT dbo.Foods (TenantId,Id,CategoryId,Code,Name,CaloriesPer100g,ProteinPer100g,CarbsPer100g,FatPer100g,CreatedByUserId,CreatedAt)
SELECT d.TenantId,NEWID(),c.Id,f.code,f.name,f.kcal,f.protein,f.carbs,f.fat,d.UserId,SYSDATETIMEOFFSET()
FROM #demo d JOIN dbo.FoodCategories c ON d.TenantId=c.TenantId
JOIN OPENJSON(@foods) WITH (code nvarchar(100),name nvarchar(200),category nvarchar(64),kcal decimal(10,3),
protein decimal(10,3), carbs decimal(10,3), fat decimal(10,3)) f ON f.category=c.Code
WHERE NOT EXISTS (SELECT 1 FROM dbo.Foods x WHERE x.TenantId=d.TenantId AND x.Code=f.code);
INSERT dbo.PlanTemplates (TenantId,Id,Code,Name,Status,Calories,CreatedById,CreatedAt)
SELECT d.TenantId,NEWID(),t.code,t.name,'Published',t.kcal,d.UserId,SYSDATETIMEOFFSET()
FROM #demo d CROSS JOIN (VALUES ('cut',N'بلوك تخسيس متوسط',1650),('hold',N'بلوك تثبيت وزن',2100),('b1',N'بلوك 1 · تأسيس',1900)) t(code,name,kcal)
WHERE NOT EXISTS (SELECT 1 FROM dbo.PlanTemplates x WHERE x.TenantId=d.TenantId AND x.Code=t.code);
COMMIT;
"@
    $command.Parameters.Add('@categories',[System.Data.SqlDbType]::NVarChar,-1).Value=($categories | ConvertTo-Json -Compress)
    $command.Parameters.Add('@foods',[System.Data.SqlDbType]::NVarChar,-1).Value=($foods | ConvertTo-Json -Compress)
    $command.ExecuteNonQuery()
} finally { $db.Dispose() }
