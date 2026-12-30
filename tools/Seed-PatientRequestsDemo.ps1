# Run only on the local synthetic clinics after applying PatientManagement.
$ErrorActionPreference = 'Stop'
$db = [System.Data.SqlClient.SqlConnection]::new('Server=localhost;Database=NutritionPlatformDb;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=60')
try {
    $db.Open()
    $cmd=$db.CreateCommand()
    $cmd.CommandTimeout=90
    $cmd.CommandText=@"
SET XACT_ABORT ON;
BEGIN TRANSACTION;
SELECT t.TenantId, m.UserId INTO #demo
FROM dbo.Tenants t JOIN dbo.TenantMemberships m ON m.TenantId=t.TenantId
WHERE t.Slug IN ('demo-a','demo-b') AND t.DisplayName=t.Slug AND t.ClinicName=t.Slug
AND m.IsTenantOwner=1 AND m.Role=1 AND m.NormalizedUsername='DOCTOR'
AND EXISTS (SELECT 1 FROM dbo.Patients p WHERE p.TenantId=t.TenantId AND p.FullName='Synthetic Patient' AND p.PhoneNumber='00000000000');
IF (SELECT COUNT(*) FROM #demo)<>2 THROW 51000, 'Expected two seeded demo clinics', 1;
INSERT dbo.RegistrationRequests (TenantId,Id,AssignedDoctorId,FullName,PhoneNumber,Source,Age,Goal,Status,CreatedAt)
SELECT d.TenantId,NEWID(),d.UserId,f.FullName,f.PhoneNumber,f.Source,f.Age,f.Goal,'pending',SYSDATETIMEOFFSET()
FROM #demo d CROSS JOIN (VALUES
(N'Demo Online',N'01000000000',N'تسجيل ذاتي',29,N'إنقاص وزن'),
(N'Demo Clinic',N'01100000000',N'من العيادة',36,N'تغذية علاجية')
) f(FullName,PhoneNumber,Source,Age,Goal)
WHERE NOT EXISTS (SELECT 1 FROM dbo.RegistrationRequests r WITH (UPDLOCK,HOLDLOCK)
WHERE r.TenantId=d.TenantId AND r.FullName=f.FullName AND r.PhoneNumber=f.PhoneNumber);
COMMIT;
"@
    $cmd.ExecuteNonQuery()
} finally { $db.Dispose() }
