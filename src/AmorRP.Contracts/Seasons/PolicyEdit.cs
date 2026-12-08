using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Seasons;

public sealed record PolicyEdit([property: JsonRequired] int Letters);
