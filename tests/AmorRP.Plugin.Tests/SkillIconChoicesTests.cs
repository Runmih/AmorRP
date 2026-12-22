using AmorRP.Core.Combat;
using AmorRP.Plugin.Features.Seasons;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class SkillIconChoicesTests
{
    [Fact]
    public void Picker_offers_each_server_icon_once_in_the_existing_order()
    {
        var ids = SkillIconChoices.All.ToArray().Select(choice => choice.Id).ToArray();
        Assert.Distinct(ids);
        Assert.Equal(SkillIconIds.All.Order(StringComparer.Ordinal), ids.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "strike", "magic", "heal", "shield", "spark" }, ids);
    }
}
