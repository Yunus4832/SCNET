using Engine.Core.Mathematics;

using Game.Components;
using Game.Protocol;
using Game.Subsystems.Behavior;

namespace TerritoryStoneMod;

public sealed class TerritoryBlockBehavior : SubsystemBlockBehavior
{
    public event Action<ComponentCharacter, Point3>? EditRequested;

    public override ResourceId[] HandledBlocks => [TerritoryBlock.Id];

    public override bool OnEditBlock(int x, int y, int z, int value, ComponentCharacter player)
    {
        if (!TerritoryBlock.IsTerritoryValue(value, SubsystemTerrain.Catalog)) { return false; }

        EditRequested?.Invoke(player, new Point3(x, y, z));
        return true;
    }

    public override void Dispose()
    {
        EditRequested = null;
    }
}
