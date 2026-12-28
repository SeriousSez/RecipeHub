using System;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using System.Threading.Tasks;

namespace RecipeHub.ApplicationService.Services
{
    public interface IFavoriteService
    {
        Task<FavoritesResponse> Get(Guid accountId);
        Task<bool> IsFavored(Guid accountId, string title, string creator);
        Task<FavoritesResponse> Recipe(Guid accountId, FavoriteRecipeViewModel model);
        Task<FavoritesResponse> Ingredient(Guid accountId, FavoriteIngredientViewModel model);
    }
}