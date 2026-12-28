using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Configuration;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Fridge;
using RecipeHub.Domain.Entities.Grocery;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Entities.Recipe;

namespace RecipeHub.Infrastructure
{
    public class RecipeHubContext : IdentityDbContext<User>
    {
        public IConfiguration Configuration { get; }

        public RecipeHubContext()
        {

        }

        public RecipeHubContext(DbContextOptions<RecipeHubContext> options) : base(options)
        {
        }

        public RecipeHubContext(DbContextOptions<RecipeHubContext> options, IConfiguration configuration) : base(options)
        {
            Configuration = configuration;
        }

        public DbSet<UserSeeker> UserSeekers { get; set; }
        public DbSet<UserSettings> UserSettings { get; set; }
        public DbSet<ProfileSite> ProfileSites { get; set; }
        public DbSet<ProfilePhoto> ProfilePhotos { get; set; }
        public DbSet<PublicProfile> PublicProfiles { get; set; }
        public DbSet<RecipeTranslation> RecipeTranslations { get; set; }

        public DbSet<RecipeCollection> RecipeCollections { get; set; }
        public DbSet<CollectionRecipe> CollectionRecipes { get; set; }
        public DbSet<PrivateRecipe> PrivateRecipes { get; set; }
        public DbSet<Recipe> Recipes { get; set; }
        public DbSet<RecipeIngredient> RecipeIngredients { get; set; }
        public DbSet<RecipeRating> RecipeRatings { get; set; }
        public DbSet<Ingredient> Ingredients { get; set; }
        public DbSet<IngredientTranslation> IngredientTranslations { get; set; }
        public DbSet<Favorites> Favorites { get; set; }

        public DbSet<GroceryPlan> GroceryPlans { get; set; }
        public DbSet<PlannedRecipe> PlannedRecipes { get; set; }

        public DbSet<GroceryList> GroceryLists { get; set; }
        public DbSet<GroceryIngredient> GroceryIngredients { get; set; }
        public DbSet<GroceryCategoryFeedback> GroceryCategoryFeedback { get; set; }
        public DbSet<WeeklyMeal> WeeklyMeals { get; set; }
        public DbSet<ShoppingList> ShoppingLists { get; set; }
        public DbSet<ShoppingPreference> ShoppingPreferences { get; set; }
        public DbSet<ShoppingContribution> ShoppingContributions { get; set; }
        public DbSet<ShoppingOperation> ShoppingOperations { get; set; }
        public DbSet<AssistantAccount> AssistantAccounts { get; set; }
        public DbSet<AssistantDraft> AssistantDrafts { get; set; }

        public DbSet<Fridge> Fridges { get; set; }
        public DbSet<FridgeGrocery> FridgeGroceries { get; set; }

        public DbSet<Image> Images { get; set; }

        public async Task<bool> LockOwnerAsync(string owner)
        {
            if (Database.CurrentTransaction == null) throw new InvalidOperationException("Owner lock requires a transaction.");
            var rows = await Users.FromSqlInterpolated(
                $"SELECT * FROM AspNetUsers WHERE Id = {owner} FOR UPDATE").AsNoTracking().ToListAsync();
            return rows.SingleOrDefault()?.Id == owner;
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ProfileSite>(b =>
            {
                b.HasKey(x => x.OwnerId);
                b.HasOne<User>().WithOne().HasForeignKey<ProfileSite>(x => x.OwnerId).IsRequired();
                b.Property(x => x.Version).IsConcurrencyToken();
                b.Property(x => x.Draft).IsRequired().HasColumnType("mediumtext");
                b.Property(x => x.Published).HasColumnType("mediumtext");
                b.Property(x => x.Archive).HasColumnType("mediumtext");
                b.Property(x => x.Redirects).HasColumnType("text");
                b.Property(x => x.Previous).HasColumnType("mediumtext");
            });
            modelBuilder.Entity<ProfilePhoto>(b =>
            {
                b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).IsRequired();
                b.Property(x => x.Alt).HasMaxLength(240);
                b.Property(x => x.Caption).HasMaxLength(500);
                b.Property(x => x.Jpeg).IsRequired().HasColumnType("mediumblob");
            });

            modelBuilder.Entity<RecipeCollection>(b =>
            {
                b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).IsRequired();
                b.HasIndex(x => new { x.OwnerId, x.Slug }).IsUnique();
                b.Property(x => x.Title).IsRequired().HasMaxLength(100);
                b.Property(x => x.Slug).IsRequired().HasMaxLength(80);
                b.Property(x => x.Description).IsRequired().HasMaxLength(400);
                b.Property(x => x.Introduction).IsRequired().HasColumnType("text");
                b.Property(x => x.Visibility).IsRequired().HasMaxLength(10);
                b.Property(x => x.Cover).HasColumnType("mediumblob");
                b.Property(x => x.Version).IsConcurrencyToken();
            });
            modelBuilder.Entity<CollectionRecipe>(b =>
            {
                b.HasKey(x => new { x.CollectionId, x.RecipeId });
                b.HasIndex(x => new { x.CollectionId, x.Position });
                b.HasOne<RecipeCollection>().WithMany(x => x.Entries).HasForeignKey(x => x.CollectionId);
                b.HasOne(x => x.Recipe).WithMany().HasForeignKey(x => x.RecipeId);
            });
            modelBuilder.Entity<PrivateRecipe>(b =>
            {
                b.HasKey(x => x.RecipeId);
                b.HasOne<Recipe>().WithOne().HasForeignKey<PrivateRecipe>(x => x.RecipeId);
            });
            // Apply the same rule to required dependents, including queries without Include.
            modelBuilder.Entity<Recipe>().HasQueryFilter(r => !PrivateRecipes.Any(p => p.RecipeId == r.Id));
            modelBuilder.Entity<PlannedRecipe>().HasQueryFilter(r => !PrivateRecipes.Any(p => p.RecipeId == r.RecipeId));
            modelBuilder.Entity<RecipeRating>().HasQueryFilter(r => !PrivateRecipes.Any(p => p.RecipeId == r.RecipeId));
            modelBuilder.Entity<RecipeTranslation>().HasQueryFilter(r => !PrivateRecipes.Any(p => p.RecipeId == r.RecipeId));
            modelBuilder.Entity<CollectionRecipe>().HasQueryFilter(r => !PrivateRecipes.Any(p => p.RecipeId == r.RecipeId));

            modelBuilder.Entity<AssistantAccount>(b =>
            {
                b.HasKey(x => x.OwnerId);
                b.HasOne<User>().WithOne().HasForeignKey<AssistantAccount>(x => x.OwnerId).IsRequired();
                b.Property(x => x.Preferences).HasColumnType("text");
                b.Property(x => x.Grant).HasColumnType("text");
            });
            modelBuilder.Entity<AssistantDraft>(b =>
            {
                b.HasKey(x => new { x.OwnerId, x.OperationId });
                b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).IsRequired();
                b.Property(x => x.Document).IsRequired().HasColumnType("longtext");
                b.HasIndex(x => x.ExpiresUtc);
            });

            modelBuilder.Entity<WeeklyMeal>(b =>
            {
                b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).IsRequired();
                b.HasIndex(x => new { x.OwnerId, x.PlannedDate, x.MealSlot }).IsUnique();
                b.Property(x => x.MealSlot).IsRequired().HasMaxLength(16);
                b.Property(x => x.Document).IsRequired().HasColumnType("longtext");
            });
            modelBuilder.Entity<ShoppingPreference>(b =>
            {
                b.HasKey(x => x.OwnerId);
                b.HasOne<User>().WithOne().HasForeignKey<ShoppingPreference>(x => x.OwnerId).IsRequired();
                b.Property(x => x.Document).IsRequired().HasColumnType("text");
            });
            modelBuilder.Entity<ShoppingList>(b =>
            {
                b.HasIndex(x => x.OwnerId).IsUnique();
                b.HasOne<User>().WithOne().HasForeignKey<ShoppingList>(x => x.OwnerId).IsRequired();
                b.Property(x => x.Version).IsConcurrencyToken();
            });
            modelBuilder.Entity<ShoppingContribution>(b =>
            {
                b.HasKey(x => new { x.ListId, x.ItemId });
                b.HasOne<ShoppingList>().WithMany().HasForeignKey(x => x.ListId);
                b.HasIndex(x => new { x.ListId, x.SnapshotId, x.LineNumber }).IsUnique();
                b.HasIndex(x => new { x.ListId, x.DeletedUtc });
                b.Property(x => x.Amount).HasPrecision(28, 12);
                b.Property(x => x.Name).IsRequired().HasMaxLength(200);
                b.Property(x => x.AmountType).IsRequired().HasMaxLength(48);
                b.Property(x => x.Source).IsRequired().HasMaxLength(16);
                b.Property(x => x.SourceWeek).HasColumnType("char(10)");
                b.Property(x => x.SourceRecipeTitle).HasMaxLength(300);
                b.Property(x => x.SourceRecipeCreator).HasMaxLength(256);
                b.Property(x => x.Category).HasMaxLength(100);
                b.Property(x => x.Description).HasColumnType("text");
                b.Property(x => x.Occurrences).HasColumnType("text");
            });
            modelBuilder.Entity<ShoppingOperation>(b =>
            {
                b.HasKey(x => new { x.ListId, x.OperationId });
                b.HasOne<ShoppingList>().WithMany().HasForeignKey(x => x.ListId);
                b.HasIndex(x => new { x.ListId, x.Digest }).IsUnique();
                b.HasIndex(x => new { x.ListId, x.SnapshotId }).IsUnique();
                b.Property(x => x.Kind).IsRequired().HasMaxLength(16);
                b.Property(x => x.RequestHash).IsRequired().HasColumnType("char(64)");
                b.Property(x => x.Digest).HasColumnType("char(64)");
                b.Property(x => x.AcceptedLines).HasColumnType("text");
            });

            modelBuilder.Entity<Recipe>()
                .HasOne(recipe => recipe.Creator)
                .WithMany()
                .HasForeignKey("CreatorId")
                .IsRequired(false);

            modelBuilder.Entity<RecipeTranslation>()
                .HasOne(translation => translation.Recipe)
                .WithMany()
                .HasForeignKey(translation => translation.RecipeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<RecipeTranslation>()
                .HasIndex(translation => new { translation.RecipeId, translation.Language })
                .IsUnique();

            modelBuilder.Entity<PublicProfile>()
                .HasOne(profile => profile.User)
                .WithMany()
                .HasForeignKey(profile => profile.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Recipe>()
                .HasOne(recipe => recipe.Image)
                .WithMany()
                .HasForeignKey(recipe => recipe.ImageId)
                .IsRequired(false);

            modelBuilder.Entity<RecipeRating>()
                .HasIndex(rating => new { rating.RecipeId, rating.UserId })
                .IsUnique();

            modelBuilder.Entity<Favorites>()
                .HasOne(favorites => favorites.User)
                .WithMany()
                .HasForeignKey(favorites => favorites.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PlannedRecipe>()
                .HasOne(plan => plan.User)
                .WithMany()
                .HasForeignKey(plan => plan.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PlannedRecipe>()
                .HasOne(plan => plan.Recipe)
                .WithMany()
                .HasForeignKey(plan => plan.RecipeId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PlannedRecipe>()
                .HasIndex(plan => new { plan.UserId, plan.PlannedDate });

            modelBuilder.Entity<RecipeRating>()
                .HasOne(rating => rating.Recipe)
                .WithMany(recipe => recipe.Ratings)
                .HasForeignKey(rating => rating.RecipeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<RecipeRating>()
                .HasOne(rating => rating.User)
                .WithMany()
                .HasForeignKey(rating => rating.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<GroceryCategoryFeedback>()
                .HasIndex(feedback => new { feedback.IngredientName, feedback.Category })
                .IsUnique();

            modelBuilder.Entity<IngredientTranslation>()
                .HasIndex(translation => new { translation.IngredientName, translation.Language })
                .IsUnique();

            var stringListComparer = new ValueComparer<List<string>>(
                (left, right) => left != null && right != null && left.SequenceEqual(right),
                value => value == null ? 0 : value.Aggregate(0, (hash, item) => HashCode.Combine(hash, item == null ? 0 : item.GetHashCode())),
                value => value == null ? new List<string>() : value.ToList());

            modelBuilder.Entity<Recipe>()
                .Property(r => r.Categories)
                .HasConversion(
                    v => string.Join(";", v),
                    v => string.IsNullOrWhiteSpace(v)
                        ? new List<string>()
                        : v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList())
                .Metadata.SetValueComparer(stringListComparer);

            modelBuilder.Entity<Recipe>()
                .Property(r => r.Tags)
                .HasConversion(
                    v => string.Join(";", v),
                    v => string.IsNullOrWhiteSpace(v)
                        ? new List<string>()
                        : v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList())
                .Metadata.SetValueComparer(stringListComparer);
        }

        //protected override void OnModelCreating(ModelBuilder modelBuilder)½                                   
        //{
        //    string adminId = "02174cf0–9412–-afbf-59f706d72cf6";
        //    string roleId = "341743f0-asd2–42de-afbf-59kmkkmk72cf6";

        //    //seed admin role
        //    modelBuilder.Entity<IdentityRole>().HasData(new IdentityRole
        //    {
        //        Name = "Admin",
        //        NormalizedName = "ADMIN",
        //    });

        //    //create user
        //    var user = new User 
        //    { 
        //        Id = Guid.NewGuid().ToString(), 
        //        UserName = "Admin",
        //        NormalizedUserName = "ADMIN",
        //        Firstname = "Admin", 
        //        Lastname = "",
        //        Email = "recipe-hub@sezginsahin.dk",
        //        EmailConfirmed = true,
        //        PasswordHash = "471e6604ad6b4f9b85a81305feefb4f7" 
        //    };

        //    //set user password
        //    PasswordHasher<User> ph = new PasswordHasher<User>();
        //    user.PasswordHash = ph.HashPassword(user, "Admin1!");

        //    //seed user
        //    modelBuilder.Entity<User>().HasData(user);

        //    //set user role to admin
        //    modelBuilder.Entity<IdentityUserRole<string>>().HasData(new IdentityUserRole<string>
        //    {
        //        RoleId = roleId,
        //        UserId = adminId
        //    });
        //}

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            if (!optionsBuilder.IsConfigured)
            {
#if DEBUG
                optionsBuilder.UseInMemoryDatabase(databaseName: "RecipeHub");
#else
                optionsBuilder.UseMySql(Configuration.GetConnectionString("MySql"), new MySqlServerVersion(new Version(8, 0, 11)));
#endif
            }
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            UpdateLastUpdatedValues();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, System.Threading.CancellationToken cancellationToken = default)
        {
            UpdateLastUpdatedValues();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void UpdateLastUpdatedValues()
        {
            var now = DateTime.Now;
            foreach (var entry in ChangeTracker.Entries<BaseEntity>())
            {
                if (entry.State == EntityState.Added)
                {
                    if (entry.Entity.Created == default)
                        entry.Entity.Created = now;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entry.Entity.LastUpdated = now;
                }
            }
        }
    }
}
