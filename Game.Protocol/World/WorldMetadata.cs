using MessagePack;

namespace Game.Protocol.World;

[MessagePackObject]
public sealed record WorldMetadata(
    [property: Key(0)] string Name,
    [property: Key(1)] byte Mode,
    [property: Key(2)] ushort MaximumPlayers
);
