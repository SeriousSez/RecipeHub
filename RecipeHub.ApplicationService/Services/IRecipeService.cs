using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RecipeHub.ApplicationService.Services
{
    public interface IRecipeService
    {
        Task<RecipeResponse> Create(RecipeViewModel model, Guid ownerId);
        Task<RecipeResponse> AddIngredients(List<IngredientResponse> ingredients, Guid recipeId, string ownerId);
        Task<Recipe> Get(RecipeResponse model);
        Task<RecipeResponse> Get(Guid id);
        Task<RecipeResponse> GetByShortId(string shortId);
        Task<RecipeResponse> Get(string title, string creator);
        Task<IEnumerable<RecipeResponse>> GetAll();
        Task<IEnumerable<RecipeResponse>> GetAllWithIngredients();
        Task<IEnumerable<RecipeResponse>> GetAll(string creator);
        Task<List<RecipeResponse>> GetAllByIngredient(IngredientResponse model);
        Task<RecipeResponse> Update(RecipeUpdateViewModel model, Guid recipeId, string ownerId);
        Task<bool> DeleteRecipeIngredient(Guid id, string ownerId);
        Task<Recipe> Delete(Guid id, string ownerId);
    }
}