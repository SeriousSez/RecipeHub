using Microsoft.EntityFrameworkCore;
using RecipeHub.Infrastructure;
using RecipeHub.Api.Security;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.Domain.Models;
using System;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers
{
    [ApiController]
    [Route("[controller]")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    public class FridgeController : ControllerBase
    {
        private readonly ILogger<GroceryController> _logger;
        private readonly IFridgeService _fridgeService;

        private readonly RecipeHubContext _context;

        public FridgeController(RecipeHubContext context, ILogger<GroceryController> logger, IFridgeService fridgeService)
        {
            _context = context;
            _logger = logger;
            _fridgeService = fridgeService;
        }

        private Task<bool> OwnsFridge(Guid fridgeId)
        {
            var owner = User.AccountId();
            return _context.Fridges.AnyAsync(f => f.Id == fridgeId && f.User.Id == owner);
        }

        [HttpGet("get")]
        public async Task<IActionResult> Get(Guid userId)
        {
            if (!User.Owns(userId)) return Forbid();
            var fridges = await _fridgeService.Get(userId);
            if (fridges == null)
            {
                _logger.LogError("Failed to fetch Fridges!");
                return new NotFoundObjectResult("Failed to fetch Fridges!");
            }

            _logger.LogTrace("Fridges fetched! Fridges: {@Fridges}", fridges);
            return new OkObjectResult(fridges);
        }

        [HttpPost("add")]
        public async Task<IActionResult> Add([FromBody] FridgeModel model)
        {
            var owner = await _context.Users.FindAsync(User.AccountId());
            if (owner == null) return Unauthorized();
            await _fridgeService.Add(model, owner);

            return new OkResult();
        }

        [HttpPut("retire")]
        public async Task<IActionResult> Retire(Guid fridgeId)
        {
            if (!await OwnsFridge(fridgeId)) return NotFound();
            await _fridgeService.Retire(fridgeId);

            return new OkResult();
        }

        [HttpPut("unretire")]
        public async Task<IActionResult> UnRetire(Guid fridgeId)
        {
            if (!await OwnsFridge(fridgeId)) return NotFound();
            await _fridgeService.UnRetire(fridgeId);

            return new OkResult();
        }

        [HttpGet("getgroceries")]
        public async Task<IActionResult> GetGroceries(Guid fridgeId)
        {
            if (!await OwnsFridge(fridgeId)) return NotFound();
            var groceries = await _fridgeService.GetGroceries(fridgeId);
            if (groceries == null)
            {
                _logger.LogError("Failed to fetch Groceries!");
                return new NotFoundObjectResult("Failed to fetch Groceries!");
            }

            _logger.LogTrace("Groceries fetched! Groceries: {@Groceries}", groceries);
            return new OkObjectResult(groceries);
        }

        [HttpPost("addgrocery")]
        public async Task<IActionResult> AddGrocery([FromBody] FridgeGroceryModel model)
        {
            if (!await OwnsFridge(model.FridgeId)) return NotFound();
            await _fridgeService.AddGrocery(model);

            return new OkResult();
        }

        [HttpPost("removegrocery")]
        public async Task<IActionResult> RemoveGrocery(Guid id)
        {
            var owner = User.AccountId();
            if (!await _context.FridgeGroceries.AnyAsync(g => g.Id == id &&
                _context.Fridges.Any(f => f.Id == g.FridgeId && f.User.Id == owner))) return NotFound();
            await _fridgeService.RemoveGrocery(id);

            return new OkResult();
        }
    }
}
