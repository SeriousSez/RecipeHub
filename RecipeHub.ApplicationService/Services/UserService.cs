using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure.Managers;
using RecipeHub.Infrastructure.Repositories;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text.Json;
using System.Linq;

namespace RecipeHub.ApplicationService.Services
{
    public class UserService : IUserService
    {
        private readonly ILogger<UserService> _logger;
        private readonly UserManager<User> _userManager;
        private readonly IUserRepository _userRepository;
        private readonly IIdentityManager _identityManager;
        private readonly IFavoriteRepository _favoriteRepository;
        private readonly IRecipeRepository _recipeRepository;
        private readonly IFridgeService _fridgeService;
        private readonly IPublicProfileRepository _publicProfileRepository;

        public UserService(
            ILogger<UserService> logger,
            UserManager<User> userManager,
            IUserRepository userRepository,
            IIdentityManager identityManager,
            IFavoriteRepository favoriteRepository,
            IRecipeRepository recipeRepository,
            IFridgeService fridgeService,
            IPublicProfileRepository publicProfileRepository)
        {
            _logger = logger;
            _userManager = userManager;
            _userRepository = userRepository;
            _identityManager = identityManager;
            _favoriteRepository = favoriteRepository;
            _recipeRepository = recipeRepository;
            _fridgeService = fridgeService;
            _publicProfileRepository = publicProfileRepository;
        }

        public async Task<IdentityResult> Create(RegistrationViewModel model)
        {
            var userIdentity = DtoMapping.Entity(model);
            var result = await _userManager.CreateAsync(userIdentity, model.Password);
            if (result.Succeeded == false)
                return result;

            _logger.LogTrace("Created UserIdentity. Result: {@Result}", result);

            if (string.IsNullOrEmpty(model.Role) == false)
            {
                if (await _identityManager.RoleExistsAsync(model.Role) == false)
                    await _identityManager.CreateRoleAsync(model.Role);

                await _identityManager.AddUserToRoleAsync(userIdentity.Id, model.Role);
                _logger.LogTrace("Added User: {Username} to Role: {Role}. Result: {@Result}", model.Username, model.Role, result);
            }

            //await _userRepository.Create(userIdentity);
            //await _userManager.CreateAsync(userIdentity, model.Password);

            await EnsureSettingsExists(userIdentity);

            await _favoriteRepository.Create(new Favorites { UserId = userIdentity.Id });

            return result;
        }

        public async Task<UserResponse> Update(Guid accountId, UserUpdateViewModel model)
        {
            var user = await _userRepository.GetByUserId(accountId);
            if (user == null || !string.Equals(user.Email, model.Email, StringComparison.OrdinalIgnoreCase))
                return null;

            // Changing the login email requires separate verification. Roles are admin-only.
            user.UserName = model.Username;
            if (!model.PreserveProfileName)
            {
                user.Firstname = model.FirstName;
                user.Lastname = model.LastName;
            }
            var result = await _userManager.UpdateAsync(user);
            if (!result.Succeeded) return null;
            var response = DtoMapping.Response(user);
            response.Role = await _identityManager.GetUserRole(user);
            return response;
        }

        public async Task<PublicProfileResponse> GetOwnProfile(Guid id)
        {
            var user = await _userRepository.GetByUserId(id);
            if (user == null) return null;
            return await BuildPublicProfileResponse(user, await GetPublicProfile(user, persistDefault: false));
        }

        public async Task<PublicProfileResponse> GetPublicProfile(string username)
        {
            var user = await _userRepository.GetByUserName(username);
            if (user == null)
                return null;

            var profile = await GetPublicProfile(user, persistDefault: false);
            if (!profile.IsPublic)
                return null;

            return await BuildPublicProfileResponse(user, profile);
        }

        public async Task<PublicProfileResponse> UpdatePublicProfile(PublicProfileUpdateViewModel model)
        {
            var user = await _userRepository.GetByUserId(model.UserId);
            if (user == null)
                return null;

            var profile = await GetPublicProfile(user, persistDefault: true);
            profile.Bio = (model.Bio ?? string.Empty).Trim();
            if (profile.Bio.Length > 500)
                profile.Bio = profile.Bio[..500];

            if (model.FirstName != null) user.Firstname = model.FirstName.Trim();
            if (model.LastName != null) user.Lastname = model.LastName.Trim();
            if (!model.PreserveVisibility) profile.IsPublic = model.IsPublic;
            profile.ProfileTheme = new[] { "Garden", "Midnight", "Citrus" }.Contains(model.ProfileTheme) ? model.ProfileTheme : "Garden";

            // A withdrawn selection is absent from the public projection. Keep it on unrelated edits.
            if (!model.PreserveFeaturedRecipes)
            {
                var ownedRecipes = (await _recipeRepository.GetAllByCreatorId(user.Id)).Select(recipe => recipe.Id).ToHashSet();
                var featuredIds = (model.FeaturedRecipeIds ?? new List<Guid>())
                    .Where(ownedRecipes.Contains)
                    .Distinct()
                    .Take(3)
                    .ToList();
                profile.FeaturedRecipeIds = JsonSerializer.Serialize(featuredIds);
            }

            await _publicProfileRepository.Update(profile);
            return await BuildPublicProfileResponse(user, profile);
        }

        private async Task<PublicProfile> GetPublicProfile(User user, bool persistDefault)
        {
            var profile = await _publicProfileRepository.GetByUserId(user.Id);
            if (profile != null)
                return profile;

            profile = new PublicProfile
            {
                UserId = user.Id,
                Bio = string.Empty,
                IsPublic = true,
                ProfileTheme = "Garden",
                FeaturedRecipeIds = "[]"
            };
            if (persistDefault) await _publicProfileRepository.Create(profile);
            return profile;
        }

        private async Task<PublicProfileResponse> BuildPublicProfileResponse(User user, PublicProfile profile)
        {
            var featuredIds = JsonSerializer.Deserialize<List<Guid>>(profile.FeaturedRecipeIds ?? "[]") ?? new List<Guid>();
            var recipes = await _recipeRepository.GetAllByCreatorId(user.Id);
            var recipesById = recipes.ToDictionary(recipe => recipe.Id);

            return new PublicProfileResponse
            {
                User = new UserResponse { UserName = user.UserName, FirstName = user.Firstname, LastName = user.Lastname },
                Bio = profile.Bio,
                IsPublic = profile.IsPublic,
                ProfileTheme = profile.ProfileTheme,
                FeaturedRecipes = featuredIds
                    .Where(recipesById.ContainsKey)
                    .Select(id =>
                    {
                        var response = DtoMapping.Response(recipesById[id]);
                        response.Creator = user.UserName;
                        response.CreatorPublic = profile.IsPublic;
                        return response;
                    })
                    .ToList()
            };
        }

        public async Task<IdentityResult> Delete(UserResponse model)
        {
            var userIdentity = await _userRepository.GetByUserId(model.Id);

            await DeleteUserForeignEntities(userIdentity);
            var result = await _userManager.DeleteAsync(userIdentity);
            if (result.Succeeded == false)
                return result;

            _logger.LogTrace("Deleted UserIdentity. Result: {@Result}", result);


            return result;
        }

        public async Task<UserResponse> Get(Guid id)
        {
            var user = await _userRepository.Get(id);
            var userResponse = DtoMapping.Response(user);
            userResponse.Role = await _identityManager.GetUserRole(user);

            return userResponse;
        }

        public async Task<User> GetEntity(Guid id)
        {
            var user = await _userRepository.Get(id);
            if (user == null)
                return null;

            return user;
        }

        public async Task<UserResponse> GetByUserId(Guid id)
        {
            var user = await _userRepository.GetByUserId(id);
            var userResponse = DtoMapping.Response(user);
            userResponse.Role = await _identityManager.GetUserRole(user);

            return userResponse;
        }

        public async Task<UserResponse> GetByUserName(string userName)
        {
            var user = await _userRepository.GetByUserName(userName);
            if (user == null)
                return null;

            var userResponse = DtoMapping.Response(user);
            userResponse.Role = await _identityManager.GetUserRole(user);

            return userResponse;
        }

        public async Task<UserResponse> GetByEmail(string email)
        {
            var user = await _userRepository.GetByEmail(email);
            if (user == null)
                return null;

            var userResponse = DtoMapping.Response(user);
            userResponse.Role = await _identityManager.GetUserRole(user);

            return userResponse;
        }

        public async Task<IEnumerable<UserResponse>> GetAll()
        {
            var users = await _userRepository.GetAll();

            var userList = new List<UserResponse>();
            foreach (var user in users)
            {
                var userResponse = DtoMapping.Response(user);
                userResponse.Role = await _identityManager.GetUserRole(user);
                userList.Add(userResponse);
            }

            return userList;
        }

        public List<string> GetRoles()
        {
            return _identityManager.GetAllRoles();
        }

        public async Task AddRoleToUser(UserResponse user)
        {
            if (await _identityManager.RoleExistsAsync(user.Role) == false)
                await _identityManager.CreateRoleAsync(user.Role);

            var userIdentity = await _userRepository.GetByUserName(user.UserName);

            await _identityManager.AddUserToRoleAsync(userIdentity.Id, user.Role);
            _logger.LogTrace($"Added User: {user.UserName} to Role: {user.Role}");
        }

        private async Task CreateSettings(User user)
        {
            if (user == null)
                return;

            var existingSettings = await _userRepository.GetSettings(user);
            if (existingSettings != null)
                return;

            var settings = CreateDefaultSettings(user);

            await _userRepository.CreateSettings(settings);
        }

        public async Task<(int Created, int Existing)> BackfillMissingSettings()
        {
            var users = await _userRepository.GetAll();
            var created = 0;
            var existing = 0;

            foreach (var user in users)
            {
                if (user == null)
                    continue;

                var settings = await _userRepository.GetSettings(user);
                if (settings != null)
                {
                    existing++;
                    continue;
                }

                await _userRepository.CreateSettings(CreateDefaultSettings(user));
                created++;
            }

            return (created, existing);
        }

        public async Task<UserSettingsResponse> UpdateSettings(UserSettingsUpdateViewModel model)
        {
            try
            {
                var user = await _userRepository.GetByUserId(model.UserId);
                if (user == null)
                    return null;

                var settings = await EnsureSettingsExists(user);
                if (settings == null)
                    return null;

                settings.PreferredLanguage = model.PreferredLanguage ?? settings.PreferredLanguage ?? "English";
                settings.Theme = string.IsNullOrWhiteSpace(model.Theme) ? settings.Theme ?? "Light" : model.Theme;
                settings.RecipesTheme = string.IsNullOrWhiteSpace(model.RecipesTheme) ? settings.RecipesTheme ?? "Pretty" : model.RecipesTheme;
                settings.MyRecipesTheme = string.IsNullOrWhiteSpace(model.MyRecipesTheme) ? settings.MyRecipesTheme ?? settings.RecipesTheme ?? "Pretty" : model.MyRecipesTheme;

                await _userRepository.UpdateSettings(settings);

                var response = DtoMapping.Response(settings);
                response.MyRecipesTheme = settings.MyRecipesTheme ?? settings.RecipesTheme ?? "Pretty";
                return response;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falling back to default user settings because the settings table schema is out of sync for user {UserId}", model?.UserId);
                return new UserSettingsResponse
                {
                    PreferredLanguage = "English",
                    Theme = "Light",
                    RecipesTheme = "Pretty",
                    MyRecipesTheme = "Pretty"
                };
            }
        }

        public async Task<UserSettingsResponse> GetSettings(Guid id)
        {
            try
            {
                var user = await _userRepository.GetByUserId(id);
                if (user == null)
                    return null;

                var settings = await EnsureSettingsExists(user);
                if (settings == null)
                    return null;

                settings.MyRecipesTheme = settings.MyRecipesTheme ?? settings.RecipesTheme ?? "Pretty";
                var settingsResponse = DtoMapping.Response(settings);
                settingsResponse.MyRecipesTheme = settings.MyRecipesTheme ?? "Pretty";

                return settingsResponse;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falling back to default user settings because the settings table schema is out of sync for user {UserId}", id);
                return new UserSettingsResponse
                {
                    PreferredLanguage = "English",
                    Theme = "Light",
                    RecipesTheme = "Pretty",
                    MyRecipesTheme = "Pretty"
                };
            }
        }

        private async Task DeleteUserForeignEntities(User user)
        {
            var favorites = await _favoriteRepository.GetByUserForDeletion(user);
            if (favorites != null)
            {
                // Favorite links do not confer ownership of the shared recipes or ingredients.
                await _favoriteRepository.Delete(favorites);
            }

            var settings = await _userRepository.GetSettings(user);
            if (settings != null)
                await _userRepository.DeleteSettings(settings);
        }

        private async Task<UserSettings> EnsureSettingsExists(User user)
        {
            if (user == null)
                return null;

            var settings = await _userRepository.GetSettings(user);
            if (settings != null)
                return settings;

            return await _userRepository.CreateSettings(CreateDefaultSettings(user));
        }

        private static UserSettings CreateDefaultSettings(User user)
        {
            return new UserSettings
            {
                Theme = "Light",
                RecipesTheme = "Pretty",
                MyRecipesTheme = "Pretty",
                PantryItems = "[]",
                UserId = user.Id,
                Identity = user
            };
        }
    }
}
