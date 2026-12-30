using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NutritionPlatform.Api.Authentication;
using NutritionPlatform.Api.Tenancy;
using NutritionPlatform.Application.Authentication;

namespace NutritionPlatform.Api.Controllers;

[ApiController, Route("api/auth"), Authorize, EnableRateLimiting("accounts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthController(IAccountService accounts, AccessTokens tokens,
    IConfiguration configuration, IRecoveryDelivery delivery, IDataProtectionProvider protection) : ControllerBase
{
    private const string CookieName = "__Host-nutrition-refresh";
    private string Slug => TenantHost.Slug(Request.Host, configuration) ?? "";
    private Guid Subject => Guid.Parse(User.FindFirstValue("sub")!);
    private Guid Family => Guid.Parse(User.FindFirstValue("sid")!);
    private static CookieOptions Cookie(DateTimeOffset? expires = null) => new()
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = expires
    };

    private ActionResult<AccessResponse> Complete(LoginResult? result)
    {
        if (result == null) return Unauthorized(new { error = "invalid_credentials" });
        Response.Cookies.Append(CookieName, result.Refresh, Cookie(result.Persistent ? result.ExpiresAt : null));
        return tokens.Issue(result);
    }

    private ITimeLimitedDataProtector TicketProtector =>
        protection.CreateProtector("PatientActivation.v1", Slug).ToTimeLimitedDataProtector();

    [HttpPost("activate/validate"), AllowAnonymous]
    public async Task<ActionResult<ActivationPreview>> ValidateCode(ValidateActivation input, CancellationToken ct)
    {
        try
        {
            var result = await accounts.ValidateAsync(Slug, input.Code, ct);
            var ticket = TicketProtector.Protect(result.CodeId.ToString("N"), TimeSpan.FromMinutes(5));
            return new ActivationPreview(result.Name, result.Phone, result.Gender, ticket);
        }
        catch (ActivationError error) { return StatusCode(error.Status, new { error = error.Message }); }
    }

    [HttpPost("activate"), AllowAnonymous]
    public async Task<ActionResult<AccessResponse>> Activate(ActivatePatient input, CancellationToken ct)
    {
        if (Slug.Length == 0) return BadRequest(new { error = "wrong" });
        Guid codeId;
        try
        {
            if (!Guid.TryParseExact(TicketProtector.Unprotect(input.Ticket), "N", out codeId))
                return BadRequest(new { error = "wrong" });
        }
        catch (CryptographicException) { return BadRequest(new { error = "wrong" }); }
        try
        {
            return Complete(await accounts.ActivateAsync(Slug, codeId, input, Request.Headers.UserAgent.ToString(), ct));
        }
        catch (ActivationError error) { return StatusCode(error.Status, new { error = error.Message }); }
    }

    [HttpPost("login"), AllowAnonymous]
    public async Task<ActionResult<AccessResponse>> Login(LoginRequest request) =>
        Complete(await accounts.LoginAsync(Slug, request, Request.Headers.UserAgent.ToString()));

    [HttpPost("refresh"), AllowAnonymous]
    public async Task<ActionResult<AccessResponse>> Refresh() =>
        Complete(await accounts.RotateAsync(Slug, Request.Cookies[CookieName] ?? ""));

    [HttpGet("me")]
    public async Task<ActionResult<Profile>> Me() =>
        await accounts.MeAsync(Subject) is { } profile ? Ok(profile) : Unauthorized();

    [HttpGet("sessions")]
    public Task<List<SessionInfo>> Sessions() => accounts.SessionsAsync(Subject, Family);

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id)
    {
        await accounts.RevokeAsync(Subject, id);
        if (id == Family) Response.Cookies.Delete(CookieName, Cookie());
        return NoContent();
    }

    [HttpPost("logout")]
    public Task<IActionResult> Logout() => Revoke(Family);

    [HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll()
    {
        await accounts.RevokeAsync(Subject, null);
        Response.Cookies.Delete(CookieName, Cookie());
        return NoContent();
    }

    [HttpPost("forgot-password"), AllowAnonymous]
    public async Task<IActionResult> Forgot(ForgotRequest request)
    {
        if (!delivery.Enabled) return StatusCode(503, new { error = "recovery_delivery_unavailable" });
        await accounts.RequestResetAsync(Slug, request.Identifier);
        return Accepted(new { status = "request_received" });
    }

    [HttpPost("reset-password/validate"), AllowAnonymous]
    public async Task<IActionResult> ValidateLink(TokenRequest request) =>
        await accounts.ValidateAsync(Slug, request.Token) is { } expiresAt
            ? Ok(new { valid = true, expiresAt }) : BadRequest(new { error = "invalid_reset_link" });

    [HttpPost("reset-password"), AllowAnonymous]
    public async Task<IActionResult> Reset(ResetRequest request)
    {
        if (!PasswordPolicy.Accepts(request.NewPassword, request.ConfirmPassword))
            return BadRequest(new { error = "invalid_password" });
        if (!await accounts.ResetAsync(Slug, request))
            return BadRequest(new { error = "invalid_reset_link" });
        Response.Cookies.Delete(CookieName, Cookie());
        return NoContent();
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> Change(ChangeRequest request)
    {
        if (!await accounts.ChangeAsync(Subject, request))
            return BadRequest(new { error = "invalid_password" });
        Response.Cookies.Delete(CookieName, Cookie());
        return NoContent();
    }
}
