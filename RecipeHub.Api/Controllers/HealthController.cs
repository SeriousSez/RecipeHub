using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Infrastructure;
using System.Reflection;
using System.Linq;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class HealthController : ControllerBase
    {
        [AllowAnonymous]
        [HttpGet("ping")]
        public async Task<IActionResult> Ping([FromServices] RecipeHubContext context)
        {
            if (context.Database.IsRelational() && (await context.Database.GetPendingMigrationsAsync()).Any())
                return StatusCode(503);
            var version = typeof(HealthController).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return Ok(new { revision = version?.Split('+').LastOrDefault() });
        }
    }
}
