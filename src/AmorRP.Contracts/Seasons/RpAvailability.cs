namespace AmorRP.Contracts.Seasons;

public sealed record RpAvailability(bool Available, string Location = "", string Message = "")
{
    public const int LocationLimit = 60, MessageLimit = 150;
    public bool Valid() => Location is { Length: <= LocationLimit } && Message is { Length: <= MessageLimit }
        && !Location.Any(char.IsControl) && !Message.Any(c => char.IsControl(c) && c != '\n');
}

public sealed record RpDirectoryEntry(Guid Id, string Name, string World, string State, RpAvailability? Availability = null);
