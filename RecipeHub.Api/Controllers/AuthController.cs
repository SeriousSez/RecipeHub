using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RecipeHub.ApplicationService.Services;
using RecipeHub.Domain.Models;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers
{
    [Route("[controller]")]
    [EnableRateLimiting("AccountAccess")]
    public class AuthController : Controller
    {
        private readonly IAuthService _authService;

        public AuthController(IAuthService authService)
        {
            _authService = authService;
        }

        // POST api/auth/login
        [AllowAnonymous]
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] CredentialsViewModel credentials)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var response = await _authService.Login(credentials);
            if (response == null)
                return Unauthorized(new { code = "invalid_credentials" });

            if (!response.EmailConfirmed)
                return StatusCode(403, new
                {
                    Code = "email_confirmation_required",
                    Email = response.Email,
                    Message = "Please confirm your email address before logging in."
                });

            //var json = JsonConvert.SerializeObject(response, _serializerSettings);
            return new OkObjectResult(response);
        }

        [AllowAnonymous]
        [HttpPost("forgotpassword")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (string.IsNullOrWhiteSpace(model?.Email)) return BadRequest();
            var response = await _authService.GeneratePasswordResetToken(model);

            return new OkObjectResult(response);
        }

        [AllowAnonymous]
        [HttpPost("resetpassword")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (string.IsNullOrWhiteSpace(model?.Email) || string.IsNullOrWhiteSpace(model.Token) ||
                string.IsNullOrEmpty(model.Password)) return BadRequest();
            var result = await _authService.ResetPassword(model);
            if (result.Succeeded == false)
                return BadRequest("Invalid or expired link.");

            return new OkResult();
        }

        [AllowAnonymous]
        [HttpGet("confirmemail")]
        public async Task<IActionResult> ConfirmEmail(string userId, string token)
        {
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token))
                return BadRequest("The confirmation link is incomplete.");

            var result = await _authService.ConfirmEmail(userId, token);
            if (!result.Succeeded)
                return BadRequest("Invalid or expired link.");

            return Ok();
        }

        [AllowAnonymous]
        [HttpPost("resendconfirmation")]
        public async Task<IActionResult> ResendConfirmation([FromBody] ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model?.Email))
                return BadRequest(ModelState);

            await _authService.SendEmailConfirmation(model.Email);
            return Ok(new { Message = "If the account needs confirmation, an email has been requested." });
        }
    }
}
