using Microsoft.AspNetCore.Identity;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using System.Threading.Tasks;

namespace RecipeHub.ApplicationService.Services
{
    public interface IAuthService
    {
        Task<LoginResponse> Login(CredentialsViewModel request);
        Task<PasswordResetRequestResponse> GeneratePasswordResetToken(ForgotPasswordViewModel request);
        Task<IdentityResult> ResetPassword(ResetPasswordViewModel request);
        Task<IdentityResult> SendEmailConfirmation(string email);
        Task<IdentityResult> ConfirmEmail(string userId, string token);
    }
}
