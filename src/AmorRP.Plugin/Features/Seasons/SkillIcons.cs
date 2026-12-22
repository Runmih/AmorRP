using AmorRP.Core.Combat;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

internal static class SkillIcons
{
    public static FontAwesomeIcon Resolve(string id) => id switch
    {
        SkillIconIds.Strike => FontAwesomeIcon.Khanda,
        SkillIconIds.Magic => FontAwesomeIcon.WandSparkles,
        SkillIconIds.Heal => FontAwesomeIcon.Heartbeat,
        SkillIconIds.Shield => FontAwesomeIcon.ShieldAlt,
        _ => FontAwesomeIcon.Star
    };
}
