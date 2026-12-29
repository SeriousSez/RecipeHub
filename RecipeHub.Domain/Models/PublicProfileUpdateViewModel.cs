using System;
using System.Collections.Generic;

namespace RecipeHub.Domain.Models
{
    public class PublicProfileUpdateViewModel
    {
        public Guid UserId { get; set; }
        // Optional additions keep existing clients' replacement semantics.
        [System.ComponentModel.DataAnnotations.MaxLength(256)]
        public string FirstName { get; set; }
        [System.ComponentModel.DataAnnotations.MaxLength(256)]
        public string LastName { get; set; }
        public bool PreserveFeaturedRecipes { get; set; }
        public bool PreserveVisibility { get; set; }
        public string Bio { get; set; }
        public bool IsPublic { get; set; }
        public string ProfileTheme { get; set; }
        public List<Guid> FeaturedRecipeIds { get; set; } = new List<Guid>();
    }
}
