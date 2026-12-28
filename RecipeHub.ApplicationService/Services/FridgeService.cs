using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Fridge;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure.Interfaces;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RecipeHub.ApplicationService.Services
{
    public class FridgeService : IFridgeService
    {
        private readonly IFridgeRepository _fridgeRepository;
        private readonly IFridgeGroceryRepository _fridgeIngredientRepository;

        public FridgeService(IFridgeRepository fridgeRepository, IFridgeGroceryRepository fridgeIngredientRepository)
        {
            _fridgeRepository = fridgeRepository;
            _fridgeIngredientRepository = fridgeIngredientRepository;
        }

        public async Task<ICollection<FridgeResponse>> Get(Guid userId)
        {
            var fridges = await _fridgeRepository.GetAllByUserId(userId);

            return DtoMapping.Response(fridges);
        }

        public async Task Add(FridgeModel model, User owner)
        {
            var entity = DtoMapping.Entity(model);
            entity.User = owner;

            await _fridgeRepository.Create(entity);
        }

        public async Task AddHomeFridge(User user)
        {
            var fridge = new Fridge
            {
                Id = Guid.NewGuid(),
                Name = "Home",
                Purchased = DateTime.Now,
                Groceries = new List<FridgeGrocery>(),
                User = user
            };

            await _fridgeRepository.Create(fridge);
        }

        public async Task Retire(Guid fridgeId)
        {
            var fridge = await _fridgeRepository.Get(fridgeId);
            fridge.Retired = DateTime.Now;

            await _fridgeRepository.Update(fridge);
        }

        public async Task UnRetire(Guid fridgeId)
        {
            var fridge = await _fridgeRepository.Get(fridgeId);
            fridge.Retired = DateTime.MinValue;

            await _fridgeRepository.Update(fridge);
        }

        public async Task<ICollection<FridgeGroceryResponse>> GetGroceries(Guid fridgeId)
        {
            var fridges = await _fridgeIngredientRepository.GetByFridgeId(fridgeId);

            return DtoMapping.Response(fridges);
        }

        public async Task AddGrocery(FridgeGroceryModel model)
        {
            var entity = DtoMapping.Entity(model);
            entity.FridgeId = model.FridgeId;

            await _fridgeIngredientRepository.Create(entity);
        }

        public async Task RemoveGrocery(Guid id)
        {
            await _fridgeIngredientRepository.Delete(id);
        }
    }
}
