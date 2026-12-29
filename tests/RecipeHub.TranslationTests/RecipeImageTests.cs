using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using RecipeHub.Api.Controllers;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Infrastructure;
using Xunit;

namespace RecipeHub.TranslationTests;

public class RecipeImageTests
{
    [Fact]
    public async Task ImagesLoadIndependentlyOfLightweightCatalogueAndNeverRebuildIt()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        TestJwt.Configure(builder.Configuration);
        new Startup(builder.Configuration).ConfigureServices(builder.Services);
        var options = new DbContextOptionsBuilder<RecipeHubContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        builder.Services.AddScoped(_ => new RecipeHubContext(options));
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
        var cache = scope.ServiceProvider.GetRequiredService<IMemoryCache>();
        var controller = ActivatorUtilities.CreateInstance<RecipeController>(scope.ServiceProvider);
        controller.ControllerContext.HttpContext = new DefaultHttpContext();
        var first = new Recipe { Image = new Image { Url = "data:image/png;base64,AQ==" } };
        var second = new Recipe { Image = new Image { Url = "data:image/jpeg;base64,Ag==" } };
        db.Recipes.AddRange(first, second);
        await db.SaveChangesAsync();

        var list = Assert.IsType<OkObjectResult>(await controller.GetAll());
        var cards = Assert.IsAssignableFrom<IEnumerable<Domain.Responses.RecipeResponse>>(list.Value);
        Assert.All(cards, card => Assert.Contains("/recipe/image/" + card.Id, card.Image.Url));
        first.Image.Url = "data:image/png;base64,Aw==";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var warm = Assert.IsType<FileContentResult>(await controller.GetRecipeImage(first.Id));
        Assert.Equal(new byte[] { 3 }, warm.FileContents);

        cache.Remove("recipes:getall:v0");
        var cold = Assert.IsType<FileContentResult>(await controller.GetRecipeImage(first.Id));
        Assert.Equal(new byte[] { 3 }, cold.FileContents);
        var other = Assert.IsType<FileContentResult>(await controller.GetRecipeImage(second.Id));
        Assert.Equal(new byte[] { 2 }, other.FileContents);
        Assert.Equal("image/jpeg", other.ContentType);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.False(cache.TryGetValue("recipes:getall:v0", out _));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task CachedRecipeUsesCurrentOwnerEvenWhenAHandleIsReassignedOrUnavailable()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        TestJwt.Configure(builder.Configuration);
        new Startup(builder.Configuration).ConfigureServices(builder.Services);
        var options = new DbContextOptionsBuilder<RecipeHubContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        builder.Services.AddScoped(_ => new RecipeHubContext(options));
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
        var controller = ActivatorUtilities.CreateInstance<RecipeController>(scope.ServiceProvider);
        controller.ControllerContext.HttpContext = new DefaultHttpContext();
        var owner = new Domain.Entities.User { UserName = "sam" };
        var recipe = new Recipe { Creator = owner, Title = "Soup" };
        db.Recipes.Add(recipe);
        await db.SaveChangesAsync();

        async Task<Domain.Responses.RecipeResponse> Read()
        {
            var result = Assert.IsType<OkObjectResult>(await controller.GetById(recipe.Id.ToString()));
            return Assert.IsType<Domain.Responses.RecipeResponse>(result.Value);
        }

        Assert.True((await Read()).CreatorPublic);
        owner.UserName = "alex";
        db.Users.Add(new Domain.Entities.User { UserName = "sam" });
        db.PublicProfiles.Add(new Domain.Entities.PublicProfile { UserId = owner.Id, IsPublic = false });
        await db.SaveChangesAsync();
        var hidden = await Read();
        Assert.Equal("alex", hidden.Creator);
        Assert.False(hidden.CreatorPublic);
        recipe.Creator = null;
        await db.SaveChangesAsync();
        var gone = await Read();
        Assert.Null(gone.Creator);
        Assert.False(gone.CreatorPublic);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("data:image/png;base64,invalid!")]
    [InlineData("data:image/png;base64,")]
    [InlineData("data:text/html;base64,AQ==")]
    [InlineData("https://example.org/photo.png")]
    public async Task ColdRequestsPreserveRedirectsAndDoNotCacheMissingImages(string url)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        await using var db = new RecipeHubContext(new DbContextOptionsBuilder<RecipeHubContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var recipe = new Recipe { Image = url == null ? null : new Image { Url = url } };
        db.Recipes.Add(recipe);
        await db.SaveChangesAsync();
        var controller = new RecipeController(null, null, cache, null, null, db, null, null, null, null);
        controller.ControllerContext.HttpContext = new DefaultHttpContext();

        var result = await controller.GetRecipeImage(recipe.Id);
        if (url?.StartsWith("https://") == true)
            Assert.Equal(url, Assert.IsType<RedirectResult>(result).Url);
        else
        {
            Assert.IsType<NotFoundResult>(result);
            Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        }
    }
}
