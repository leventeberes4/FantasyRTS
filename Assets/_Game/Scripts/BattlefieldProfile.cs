using FantasyRTS.Simulation;
using UnityEngine;

[CreateAssetMenu(menuName="Frontier/Battlefield profile")]
public sealed class BattlefieldProfile : ScriptableObject
{
    [Tooltip("Phase 1 preview settings. The live match uses its existing map.")]
    public BattlefieldSettings settings=new BattlefieldSettings();
    public LandscapeSettings landscape=new LandscapeSettings();
}
