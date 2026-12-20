using System.Text.Json;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Inventory;

public sealed partial class InventoryService
{
    private async Task<string> LearnTomeAsync(CommunityRow season, MembershipRow member, DefinitionRevisionRow revision, CancellationToken ct)
    {
        if (revision.TomeSkillId is { } skill) return await progression.LearnAsync(season, member.CharacterId, skill, ct);

        var lesson = revision.TomeUnlockJson == null ? null : JsonSerializer.Deserialize<TomeLesson>(revision.TomeUnlockJson);
        if (lesson?.ClassId is { } classId
            && SeasonClassService.Classes(season).FirstOrDefault(entry => entry.Id == classId && entry.Visibility == "private") is { } characterClass)
        {
            ApiFault.Require(!member.LearnedClassIds.Contains(classId), 409, "class_known", "You already have access to that class.");
            member.LearnedClassIds = [..member.LearnedClassIds, classId];
            member.ClassSelectionVersion++;
            return $"Unlocked the {characterClass.Name} class.";
        }
        if (lesson?.RecipeId is { } recipeId && await db.Definitions.AnyAsync(definition =>
                definition.CommunityId == season.Id && definition.Id == recipeId && definition.Private && !definition.Retired
                && !CraftingTypes.RewardItems.Contains(definition.TypeId), ct))
        {
            ApiFault.Require(!member.LearnedRecipeIds.Contains(recipeId), 409, "recipe_known", "You already know that recipe.");
            member.LearnedRecipeIds = [..member.LearnedRecipeIds, recipeId];
            return $"Learned the {lesson.Name} recipe.";
        }
        throw new ApiFault(409, "tome_skill_unavailable", "That lesson is no longer available.");
    }
}
