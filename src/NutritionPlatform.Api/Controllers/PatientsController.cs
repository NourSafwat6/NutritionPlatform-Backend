using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NutritionPlatform.Application.Patients;
using NutritionPlatform.Application.Reception;

namespace NutritionPlatform.Api.Controllers;

[ApiController, Authorize, Route("api")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PatientsController(IPatientManagement patients, IReception reception) : ControllerBase
{
    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action, int status = 200)
    {
        try { return StatusCode(status, await action()); }
        catch (ReceptionError error) { return StatusCode(error.Status, new { error = error.Message }); }
    }

    [Authorize(Policy = "Doctor"), HttpGet("doctor/patients")]
    public Task<ActionResult<PatientPage>> List(CancellationToken ct, string? q = null, string filter = "all",
        int page = 1, int pageSize = 50) => Run(() => patients.List(q, filter, page, pageSize, ct));

    [Authorize(Policy = "Doctor"), HttpPost("doctor/patients")]
    public Task<ActionResult<NewPatient>> Register(IntakeRequest input, CancellationToken ct,
        [FromQuery] Guid? registrationId = null) => Run(async () =>
    {
        var card = await reception.RegisterByDoctor(input, registrationId, ct);
        return new NewPatient(card.Id, card.Name, card.Code!, card.CodeExpiresAt);
    }, 201);

    [Authorize(Policy = "Doctor"), HttpGet("doctor/patients/{id:guid}")]
    public Task<ActionResult<PatientProfile>> FileFor(Guid id, CancellationToken ct) =>
        Run(() => patients.Profile(id, ct));

    [Authorize(Policy = "Doctor"), HttpGet("doctor/registrations")]
    public Task<ActionResult<Registration[]>> Registrations(CancellationToken ct, string status = "pending") =>
        Run(() => patients.Requests(status, ct));

    [Authorize(Policy = "Doctor"), HttpPost("doctor/registrations/{id:guid}/decision")]
    public Task<ActionResult<Registration>> Decide(Guid id, Decision decision, CancellationToken ct) =>
        Run(() => patients.Decide(id, decision.Accept, ct));

    [Authorize(Policy = "Patient"), HttpGet("patients/me")]
    public Task<ActionResult<PatientProfile>> Me(CancellationToken ct) => Run(() => patients.Profile(null, ct));

    [Authorize(Policy = "Patient"), HttpGet("patients/me/settings")]
    public Task<ActionResult<Preferences>> Settings(CancellationToken ct) => Run(() => patients.Settings(null, ct));

    [Authorize(Policy = "Patient"), HttpPut("patients/me/settings")]
    public Task<ActionResult<Preferences>> SaveSettings(Preferences input, CancellationToken ct) =>
        Run(() => patients.Settings(input, ct));
}
