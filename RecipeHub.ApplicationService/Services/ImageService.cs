using Microsoft.Extensions.Logging;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure.Repositories;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RecipeHub.ApplicationService.Services
{
    public class ImageService : IImageService
    {
        private readonly ILogger<ImageService> _logger;
        private readonly IImageRepository _imageRepository;

        public ImageService(ILogger<ImageService> logger, IImageRepository imageRepository)
        {
            _logger = logger;
            _imageRepository = imageRepository;
        }

        public async Task<Image> Create(ImageViewModel model)
        {
            var ingredient = DtoMapping.Entity(model);
            await _imageRepository.Create(ingredient);

            _logger.LogTrace("Ingredient created! Ingredient: {@Ingredient}", ingredient);

            return ingredient;
        }

        public async Task<Image> Delete(ImageResponse model)
        {
            var image = await _imageRepository.Get(model.Id);
            await _imageRepository.Delete(image);

            _logger.LogTrace("Ingredient deleted! Image: {@Image}", image);

            return image;
        }

        public async Task<IEnumerable<ImageResponse>> GetAll()
        {
            var images = await _imageRepository.GetAll();

            var imageList = new List<ImageResponse>();
            foreach (var image in images)
            {
                var imageResponse = DtoMapping.Response(image);
                imageList.Add(imageResponse);
            }

            return imageList;
        }
    }
}
