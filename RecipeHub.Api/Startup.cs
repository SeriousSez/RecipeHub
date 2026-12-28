using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text.Json.Serialization;
using RecipeHub.ApplicationService.Auth;
using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.ApplicationService.Services;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;
using RecipeHub.Infrastructure.Interfaces;
using RecipeHub.Infrastructure.Managers;
using RecipeHub.Infrastructure.Repositories;
using RecipeHub.Infrastructure.Repositories.Fridge;
using RecipeHub.Infrastructure.Repositories.Grocery;
using RecipeHub.Infrastructure.Repositories.Plan;
using System;
using System.Data.Common;
using System.IO;
using Microsoft.AspNetCore.Authorization;
using RecipeHub.Api.Security;
using RecipeHub.Api.Assistant;
using RecipeHub.Api.Services;
using RecipeHub.Api.Converters;
using System.Threading.RateLimiting;

namespace RecipeHub
{
    public class Startup
    {
        private const string CorsPolicyName = "AllowOrigin";

        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddMemoryCache();
            if (Configuration.GetValue<bool>("Assistant:Enabled"))
            {
                services.AddSingleton(AssistantOptions.Load(Configuration));
                services.AddSingleton(TimeProvider.System);
                services.AddScoped<AssistantAccess>();
                services.AddScoped<AssistantPlanning>();
                services.AddScoped<McpServer>();
                services.AddSingleton<PlanningWorker>();
                if (Configuration.GetValue<bool>("Assistant:WeeklyEnabled"))
                {
                    services.AddScoped<WeeklySchedule>();
                    services.AddHostedService<WeeklyService>();
                }
            }
            var configuredKeysPath = Configuration["DataProtection:KeysPath"] ?? Path.Combine("App_Data", "DataProtection-Keys");
            var keysPath = Path.IsPathRooted(configuredKeysPath)
                ? configuredKeysPath
                : Path.Combine(AppContext.BaseDirectory, configuredKeysPath);
            Directory.CreateDirectory(keysPath);
            services.AddDataProtection()
                .SetApplicationName("RecipeHub")
                .PersistKeysToFileSystem(new DirectoryInfo(keysPath));

            var groceryOfferRateLimit = Math.Max(1, Configuration.GetValue("GroceryOffers:RateLimitPerMinute", 20));
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = 429;
                // Admit uploads before binding base64 bodies. Covers and library
                // photos share the same decoder and a bounded FIFO on each worker.
                options.AddConcurrencyLimiter("WebsiteImage", limiter =>
                {
                    limiter.PermitLimit = 1;
                    limiter.QueueLimit = 6;
                    limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                });
                // History can include eleven near-limit JSON documents. Keep only
                // one archive materialized at a time on the shared x86 worker.
                options.AddConcurrencyLimiter("WebsiteHistory", limiter =>
                {
                    limiter.PermitLimit = 1;
                    limiter.QueueLimit = 12;
                    limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                });
                options.AddPolicy("Assistant", context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 90, Window = TimeSpan.FromMinutes(1) }));
                options.AddPolicy("AccountAccess", context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy("GroceryOffers", context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = groceryOfferRateLimit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy("RecipeTranslations", context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, Configuration.GetValue("RecipeTranslation:RateLimitPerMinute", 30)),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy("IngredientPhotoRecognition", context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, Configuration.GetValue("IngredientPhotoRecognition:RateLimitPerMinute", 10)),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy("RecipeGeneration", context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, Configuration.GetValue("RecipeGeneration:RateLimitPerMinute", 10)),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
            });

            services.AddScoped<CollectionReader>();
            services.AddScoped<SiteReader>();
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IPublicProfileRepository, PublicProfileRepository>();
            services.AddScoped<IRecipeRepository, RecipeRepository>();
            services.AddScoped<IIngredientRepository, IngredientRepository>();
            services.AddScoped<IRecipeIngredientRepository, RecipeIngredientRepository>();
            services.AddScoped<IImageRepository, ImageRepository>();
            services.AddScoped<IFavoriteRepository, FavoriteRepository>();
            services.AddScoped<IGroceryRepository, GroceryRepository>();
            services.AddScoped<IFridgeRepository, FridgeRepository>();
            services.AddScoped<IFridgeGroceryRepository, FridgeGroceryRepository>();
            services.AddScoped<IPlanRepository, PlanRepository>();

            services.AddScoped<IIdentityManager, IdentityManager>();
            services.Configure<EmailOptions>(Configuration.GetSection("Email"));
            services.AddScoped<IEmailSender, SmtpEmailSender>();

            services.AddScoped<IJwtFactory, JwtFactory>();
            services.AddScoped<IUserService, UserService>();
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<IRecipeService, RecipeService>();
            services.AddScoped<IIngredientService, IngredientService>();
            services.AddHttpClient<IIngredientClassificationService, IngredientClassificationService>(client =>
            {
                client.BaseAddress = new Uri(Configuration["OpenFoodFacts:BaseUrl"] ?? "https://world.openfoodfacts.org/");
                client.Timeout = TimeSpan.FromSeconds(4);
                client.DefaultRequestHeaders.UserAgent.ParseAdd(Configuration["OpenFoodFacts:UserAgent"] ?? "RecipeHub/1.0 (ingredient taxonomy)");
            });
            services.AddScoped<IImageService, ImageService>();
            services.AddHttpClient<OpenAiIngredientImageGenerator>();
            services.AddHttpClient<LocalStableDiffusionIngredientImageGenerator>();
            services.AddHttpClient<WikipediaIngredientImageGenerator>();
            services.AddHttpClient<IRecipeNutritionEstimator, RecipeNutritionEstimator>();
            services.AddHttpContextAccessor();
            services.AddSingleton<RecipeTranslationQueue>();
            services.AddSingleton<IRecipeTranslationQueue>(sp => sp.GetRequiredService<RecipeTranslationQueue>());
            services.AddHostedService(sp => sp.GetRequiredService<RecipeTranslationQueue>());
            services.AddHttpClient<IRecipeTranslationService, OpenAiRecipeTranslationService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(Configuration.GetValue("RecipeTranslation:TimeoutSeconds", 120));
            });
            services.AddHttpClient<IIngredientPhotoRecognitionService, OpenAiIngredientPhotoRecognitionService>();
            services.AddHttpClient<IRecipeGenerationService, OpenAiRecipeGenerationService>();
            services.AddSingleton<ProviderBudget>();
            services.AddSingleton<DealRequests>();
            void Budget(IHttpClientBuilder builder, string provider) => builder.RemoveAllLoggers()
                .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false })
                .AddHttpMessageHandler(sp => new BudgetHandler(provider, sp.GetRequiredService<ProviderBudget>()));
            Budget(services.AddHttpClient("Photon", client =>
            {
                client.BaseAddress = new Uri(Configuration["Photon:BaseUrl"] ?? "https://photon.komoot.io/");
                client.DefaultRequestHeaders.UserAgent.ParseAdd("RecipeHub/1.0 (shopping location)");
            }), "Photon");
            Budget(services.AddHttpClient("Madpris", client =>
            {
                client.BaseAddress = new Uri(Configuration["Madpris:BaseUrl"] ?? "https://madpris.gratis.dk/");
                client.Timeout = TimeSpan.FromSeconds(12);
            }), "Madpris");
            Budget(services.AddHttpClient("ShelfAtlas", client =>
            {
                client.BaseAddress = new Uri(Configuration["ShelfAtlas:BaseUrl"] ?? "https://api.shelfatlas.com/api/v1/public/catalog/");
                client.Timeout = TimeSpan.FromSeconds(9);
            }), "ShelfAtlas");
            Budget(services.AddHttpClient("CamGoz", client =>
            {
                client.BaseAddress = new Uri(Configuration["CamGoz:BaseUrl"] ?? "https://camgoz.jojapi.net/");
                client.Timeout = TimeSpan.FromSeconds(12);
            }), "CamGoz");
            Budget(services.AddHttpClient("MarketFiyati", client =>
            {
                client.BaseAddress = new Uri(Configuration["MarketFiyati:BaseUrl"] ?? "https://api.marketfiyati.org.tr/api/v2/");
                client.Timeout = TimeSpan.FromSeconds(12);
            }), "MarketFiyati");
            Budget(services.AddHttpClient("OpenPrices", client =>
            {
                client.BaseAddress = new Uri(Configuration["OpenPrices:BaseUrl"] ?? "https://prices.openfoodfacts.org/");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(Configuration["OpenPrices:UserAgent"] ?? "RecipeHub/1.0");
                client.Timeout = TimeSpan.FromSeconds(12);
            }), "OpenPrices");
            Budget(services.AddHttpClient("Primat", client =>
            {
                client.BaseAddress = new Uri(Configuration["Primat:BaseUrl"] ?? "https://primat.nu/api/v3/");
                client.Timeout = TimeSpan.FromSeconds(12);
            }), "Primat");
            Budget(services.AddHttpClient("Kassalapp", client =>
            {
                client.BaseAddress = new Uri(Configuration["Kassalapp:BaseUrl"] ?? "https://kassal.app/api/v1/");
                client.Timeout = TimeSpan.FromSeconds(12);
            }), "Kassalapp");
            services.AddScoped<IGroceryProvider, MadprisGroceryOfferService>();
            services.AddScoped<IGroceryProvider, CamGozGroceryProvider>();
            services.AddScoped<IGroceryProvider, OpenPricesGroceryProvider>();
            services.AddScoped<IGroceryProvider, PrimatGroceryProvider>();
            services.AddScoped<IGroceryProvider, KassalappGroceryProvider>();
            services.AddScoped<IGroceryOfferService, GroceryProviderService>();
            services.AddScoped<IIngredientImageGenerator, IngredientImageGenerator>();
            services.AddScoped<IFavoriteService, FavoriteService>();
            services.AddScoped<IGroceryService, GroceryService>();
            services.AddScoped<IFridgeService, FridgeService>();
            services.AddScoped<IFoodPlanService, FoodPlanService>();

            SetupDatabase(services);

            // Configure CORS - MORE PERMISSIVE for development
            services.AddCors(c =>
            {
                c.AddPolicy(CorsPolicyName, options => options
                    .WithOrigins(
                        "http://localhost:4200",
                        "https://localhost:4200",
                        "http://127.0.0.1:4200",
                        "https://127.0.0.1:4200",
                        "https://www.recipes.sezginsahin.dk",
                        "https://recipes.sezginsahin.dk"
                    )
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    .WithExposedHeaders("Authorization", "ETag")
                    .AllowCredentials());
            });

            var keys = new JwtKeyRing(Configuration);
            services.AddSingleton(keys);
            services.AddIdentity<User, IdentityRole>().AddEntityFrameworkStores<RecipeHubContext>().AddDefaultTokenProviders();
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
            }).AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.IncludeErrorDetails = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    IgnoreTrailingSlashWhenValidatingAudience = false,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = keys.Issuer,
                    ValidAudience = keys.Audience,
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                    TryAllIssuerSigningKeys = false,
                    IssuerSigningKeyResolver = (_, _, kid, _) => keys.Resolve(kid)
                };
                options.Events = new JwtBearerEvents { OnTokenValidated = BearerIdentity.ValidateAsync };
            });
            services.AddAuthorization(options =>
            {
                options.FallbackPolicy = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                    .RequireAuthenticatedUser().Build();
            });
            services.Configure<DataProtectionTokenProviderOptions>(opt => opt.TokenLifespan = TimeSpan.FromHours(2));

            services.Configure<IdentityOptions>(options =>
            {
                // Default Password settings.
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = true;
                options.Password.RequiredLength = 6;
                options.Password.RequiredUniqueChars = 0;

                options.User.RequireUniqueEmail = true;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
                options.Lockout.MaxFailedAccessAttempts = 5;
            });

            services.AddControllers().AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                options.JsonSerializerOptions.Converters.Add(new ImageViewModelJsonConverter());
            });
            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new OpenApiInfo { Title = "RecipeHub.API", Version = "v1" });
                c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme()
                {
                    Name = "Authorization",
                    Type = SecuritySchemeType.ApiKey,
                    Scheme = "Bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "Enter 'Bearer' [space] and then your valid token in the text input below.\r\n\r\nExample: \"Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9\"",
                });
                c.AddSecurityRequirement(new OpenApiSecurityRequirement
                {
                    {
                        new OpenApiSecurityScheme
                        {
                            Reference = new OpenApiReference
                            {
                                Type = ReferenceType.SecurityScheme,
                                Id = "Bearer"
                            }
                        },
                        new string[] {}
                    }
                });
            });
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env, ILogger<Startup> logger)
        {
            var connectionString = Configuration.GetConnectionString("MySql");
            var connectionBuilder = new DbConnectionStringBuilder();
            var server = "<unknown>";
            var database = "<unknown>";

            try
            {
                connectionBuilder.ConnectionString = connectionString ?? string.Empty;
                server = connectionBuilder.TryGetValue("Server", out var serverValue) ? serverValue?.ToString() : server;
                database = connectionBuilder.TryGetValue("Database", out var databaseValue) ? databaseValue?.ToString() : database;
            }
            catch
            {
                // Keep startup logging safe even when the configured connection string is malformed.
            }

            logger.LogInformation("RecipeHub runtime environment: {EnvironmentName}; database target: Server={Server}; Database={Database}", env.EnvironmentName, server, database);

            if (OpenAiRecipeTranslationService.GetApiKey(Configuration) == null)
                logger.LogWarning("No OpenAI key configured. Recipe translations will use saved content and local fallbacks.");

            // Add exception handling first to catch errors
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }
            else
            {
                // Handle in place. Re-executing a missing /error route turns the
                // original failure into an unhandled 404 and loses CORS headers.
                app.UseExceptionHandler(handler => handler.Run(async context =>
                {
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    await context.Response.WriteAsJsonAsync(new { code = "request_failed", traceId = context.TraceIdentifier });
                }));
                app.UseHsts();
            }

            // Use forwarded headers before other middleware
            app.UseForwardedHeaders(new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.All
            });

            // Log all requests for debugging - INCLUDING OPTIONS
            app.Use(async (context, next) =>
            {
                logger.LogInformation($"Request: {context.Request.Method} {context.Request.Path} from {context.Request.Headers["Origin"]}");

                await next();
                logger.LogInformation($"Response: {context.Response.StatusCode}");
            });

            // Completely disable HTTPS redirection for now
            // app.UseHttpsRedirection();

            // Swagger configuration
            if (env.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "RecipeHub v1"));
            }

            app.UseRouting();
            app.UseCors(CorsPolicyName);
            app.UseRateLimiter();
            if (app.ApplicationServices.GetService<AssistantOptions>() != null)
                app.Use(AssistantAccess.BoundBody);
            app.UseAuthentication();
            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
                if (app.ApplicationServices.GetService<AssistantOptions>() is { } assistant)
                    AssistantAccess.Map(endpoints, assistant);
                if (env.IsDevelopment()) endpoints.MapSwagger();
            });

            // Run startup data seeding only in development
            if (env.IsDevelopment())
            {
                try
                {
                    app.SeedDatabase();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error seeding database");
                }
            }
        }

        private void SetupDatabase(IServiceCollection services)
        {
            var connectionString = Configuration.GetConnectionString("MySql");

            services.AddDbContext<RecipeHubContext>(options =>
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    options.UseInMemoryDatabase(databaseName: "RecipeHub");
                    return;
                }

                try
                {
                    options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 11)));
                }
                catch
                {
                    options.UseInMemoryDatabase(databaseName: "RecipeHub");
                }
            });
        }

    }
}
