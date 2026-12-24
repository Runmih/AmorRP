using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<Member> characterDescriptionRefresh = new(TimeSpan.FromMinutes(1));
    private Member? characterDescriptionProfile;
    private bool editingProfile;
    private string nickname = "", savedNickname = "";
    private string memberDescription = "", savedMemberDescription = "";
    private string? descriptionEtag;

    private void ResetMemberDescription(Member member)
    {
        nickname = savedNickname = member.Nickname ?? "";
        memberDescription = savedMemberDescription = member.Description;
        descriptionEtag = member.Etag;
    }

    private void ClearCharacterDescription()
    {
        characterDescriptionRefresh.Reset();
        characterDescriptionProfile = null;
        editingProfile = false;
        nickname = savedNickname = "";
        memberDescription = savedMemberDescription = "";
        descriptionEtag = null;
    }

    private void DrawCharacterDescription()
    {
        if (!editingProfile && !SeasonGameplayUnavailable && characterDescriptionProfile is { } profile)
        {
            if (UiPanels.HeadingButton("Character profile", "Edit profile", "EditProfile"))
            {
                ResetMemberDescription(profile);
                editingProfile = true;
            }
        }
        else DrawSectionHeading("Character profile");
        if (session is not { } actor || community is not { } season || origin is not { } uri) return;

        if (!editingProfile && !SeasonGameplayUnavailable)
        {
            DrawProfileAvailability();
        }
        var now = DateTimeOffset.UtcNow;
        if (characterDescriptionRefresh.TryCollect(now, dataGeneration, out var loaded))
            characterDescriptionProfile = loaded;
        if (!SessionRenewalInProgress && !WriteBlocked)
            characterDescriptionRefresh.Start(now, dataGeneration, requests.Token,
                ct => client.GetAsync<Member>(uri, $"api/v2/seasons/{season.Id}/members/{actor.Character.Id}", actor.AccessToken, ct));

        DrawRefreshState(characterDescriptionRefresh, "Character description");
        if (characterDescriptionProfile is not { } member) return;
        if (SeasonGameplayUnavailable || !editingProfile)
        {
            if (member.Description.Length > 0) Wrapped(member.Description);
            else ImGui.TextDisabled("No description yet.");
            return;
        }
        // Background refreshes may update an untouched description, but must
        // preserve a draft and its concurrency token if the saved text changed.
        if (memberDescription == savedMemberDescription && nickname == savedNickname) ResetMemberDescription(member);
        else if (savedMemberDescription == member.Description && savedNickname == (member.Nickname ?? "")) descriptionEtag = member.Etag;
        ImGui.BeginDisabled(WriteBlocked);
        ImGui.InputTextWithHint("Nickname", "Leave blank for your character name", ref nickname, MemberDescriptionEdit.MaximumNickname * 4 + 1);
        WrappedInput("##CharacterDescription", ref memberDescription, 65536,
            new(-1, ImGui.GetTextLineHeightWithSpacing() * 7), maximumCharacters: MemberDescriptionEdit.MaximumCharacters);
        ImGui.EndDisabled();
        ImGui.TextDisabled($"{PlainText.Characters(memberDescription)}/{MemberDescriptionEdit.MaximumCharacters}");
        var error = PlainText.Error(memberDescription, MemberDescriptionEdit.MaximumCharacters, multiline: true, required: false);
        if (error != null) Wrapped(error);
        var conflict = savedMemberDescription != member.Description || savedNickname != (member.Nickname ?? "");
        var changed = memberDescription != member.Description || nickname != (member.Nickname ?? "");
        if (conflict) Wrapped("Your description changed elsewhere. Reload it before saving.");
        ImGui.BeginDisabled(error != null || conflict || !changed);
        if (ActionButton("Save profile"))
            Mutate("PATCH", $"api/v2/seasons/{community!.Id}/members/{member.Character.Id}/description", new MemberDescriptionEdit(memberDescription, nickname), descriptionEtag ?? member.Etag);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button(conflict ? "Reload description" : "Cancel edit"))
        {
            ResetMemberDescription(member);
            editingProfile = false;
        }
    }

    private void AcceptMemberDescriptionSave(CommandRequest request, Member member)
    {
        if (request.Operation.Kind != CommandKind.EditMemberDescription || session?.Character.Id != member.Character.Id) return;
        characterDescriptionRefresh.Invalidate();
        characterDescriptionProfile = member;
        ResetMemberDescription(member);
        editingProfile = false;
        actionResult = "Profile saved.";
    }
}
