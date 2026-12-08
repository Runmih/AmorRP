using AmorRP.Contracts.Seasons;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private PolicyValues? scheduledPolicyDraft;

    private bool WritingAllowanceEdited => scheduledPolicyDraft != new PolicyValues(nextLetters);

    private void LoadScheduledPolicy(SeasonPolicies current)
    {
        policyDraftVersion = current.Version;
        scheduledPolicyDraft = current.Next;
        nextLetters = current.Next.Letters;
    }

    private void AcceptPolicySave(SeasonPolicies updated)
    {
        policies = updated;
        LoadScheduledPolicy(updated);
    }

    private void DrawWritingAllowance()
    {
        DrawRefreshState(policyRefresh, "Writing allowance");
        if (policies is not { } policy) return;
        ImGui.TextUnformatted($"{policy.Current.Letters:N0} written items per character this week");
        ImGui.TextDisabled($"Changes take effect {policy.NextResetAt.LocalDateTime:g}.");
        var stale = policyDraftVersion != policy.Version;
        if (stale && ImGui.Button("Reload saved allowance")) LoadScheduledPolicy(policy);
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || stale);
        if (ImGui.InputInt("Books, letters and notes###WeeklyWrittenItems", ref nextLetters))
            nextLetters = Math.Clamp(nextLetters, 0, serviceLimits?.MaxWeeklyLetters ?? 10000);
        ImGui.BeginDisabled(!WritingAllowanceEdited);
        if (ActionButton("Save writing allowance"))
            Mutate("PUT", $"api/v2/seasons/{community!.Id}/policies", new PolicyEdit(nextLetters),
                ETag("policy", community.Id, policyDraftVersion));
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }
}
