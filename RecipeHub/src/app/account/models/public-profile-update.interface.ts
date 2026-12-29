export interface PublicProfileUpdate {
    userId: string;
    firstName?: string;
    lastName?: string;
    preserveFeaturedRecipes?: boolean;
    preserveVisibility?: boolean;
    bio: string;
    isPublic: boolean;
    profileTheme: string;
    featuredRecipeIds: string[];
}
