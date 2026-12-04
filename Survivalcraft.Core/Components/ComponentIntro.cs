using EntitySystem.Core;
using EntitySystem.TemplatesDatabase;

using Game.Terrains.Generation;

namespace Game.Components;

public class ComponentIntro : Component
{
    public bool PlayIntro { get; private set; }

    public Vector3 ShipPosition { get; private set; }

    public Vector2 OceanDirection { get; private set; }

    public override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
    {
        PlayIntro = valuesDictionary.GetValue<bool>("PlayIntro");
        ShipPosition = valuesDictionary.GetValue("ShipPosition", Vector3.Zero);
        OceanDirection = valuesDictionary.GetValue("OceanDirection", Vector2.Zero);
    }

    public override void Save(ValuesDictionary valuesDictionary, EntityToIdMap entityToIdMap)
    {
        valuesDictionary.SetValue("PlayIntro", PlayIntro);
        valuesDictionary.SetValue("ShipPosition", ShipPosition);
        valuesDictionary.SetValue("OceanDirection", OceanDirection);
    }

    public void AcknowledgePresentation()
    {
        if (WorldRuntimeContext.IsProjectActive(Project) && WorldRuntimeContext.For(Project).IsAuthority)
        {
            PlayIntro = false;
        }
    }

    public static Vector2 FindOceanDirection(ITerrainEnvironment environment, Vector2 position)
    {
        var closestShoreDistance = float.MaxValue;
        var result = Vector2.Zero;
        for (var i = 0; i < 36; i++)
        {
            var vector = Vector2.CreateFromAngle(i / 36f * 2f * (float)Math.PI);
            var samplePosition = position + 50f * vector;
            var shoreDistance = environment.CalculateOceanShoreDistance(samplePosition.X, samplePosition.Y);
            if (!(shoreDistance < closestShoreDistance))
            {
                continue;
            }

            result = vector;
            closestShoreDistance = shoreDistance;
        }

        return result;
    }

    public static Vector3 FindShipPosition(
        SubsystemTerrain terrain,
        Vector2 playerPosition,
        Vector2 oceanDirection
    )
    {
        var searchCenter = playerPosition + 25f * oceanDirection;
        var bestPosition = searchCenter;
        var bestScore = float.MinValue;
        for (var z = Terrain.ToCell(searchCenter.Y) - 15; z < Terrain.ToCell(searchCenter.Y) + 15; z++)
        {
            for (var x = Terrain.ToCell(searchCenter.X) - 15; x < Terrain.ToCell(searchCenter.X) + 15; x++)
            {
                var candidateScore = ScoreShipPosition(terrain, playerPosition, x, z);
                if (!(candidateScore > bestScore))
                {
                    continue;
                }

                bestScore = candidateScore;
                bestPosition = new Vector2(x, z);
            }
        }

        return new Vector3(bestPosition.X, terrain.Environment.OceanLevel + 0.5f, bestPosition.Y);
    }

    private static float ScoreShipPosition(SubsystemTerrain terrain, Vector2 playerPosition, int x, int z)
    {
        var score = 0f;
        var shoreDistance = terrain.Environment.CalculateOceanShoreDistance(x, z);
        if (shoreDistance > -8f)
        {
            score -= 100f;
        }

        score -= 0.25f * shoreDistance;
        var playerDistance = Vector2.Distance(playerPosition, new Vector2(x, z));
        score -= MathUtils.Abs(playerDistance - 20f);
        var waterDepth = 0;
        var chunkAtCell = terrain.Terrain.GetChunkAtCell(x, z, false);
        if (chunkAtCell is { HasCurrentHeightData: true })
        {
            var oceanLevel = terrain.Environment.OceanLevel;
            var sampleY = oceanLevel;
            while (sampleY >= oceanLevel - 5 && sampleY >= 0)
            {
                var cellContentsFast = chunkAtCell.GetCellContentsFast(x & 0xF, sampleY, z & 0xF);
                if (cellContentsFast != 18 && cellContentsFast != 92)
                {
                    break;
                }

                sampleY--;
                waterDepth++;
            }
        }
        else
        {
            waterDepth = 2;
        }

        if (waterDepth < 2)
        {
            score -= 100f;
        }

        return score + 2f * waterDepth;
    }
}
