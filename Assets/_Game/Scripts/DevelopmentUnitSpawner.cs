using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(UnitPresentation))]
public sealed class DevelopmentUnitSpawner : MonoBehaviour
{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [SerializeField, Min(1)] private int unitCount = 100;
    [SerializeField, Min(0.01f)] private float spacing = 1.75f;
    [SerializeField, Min(0f)] private float movementSpeed = FantasyRTS.Simulation.UnitState.DefaultMovementSpeed;
    [SerializeField, Min(0f)] private float collisionRadius = FantasyRTS.Simulation.UnitState.DefaultCollisionRadius;
    [SerializeField] private int ownerId = 1;
    [SerializeField] private Vector3 startingPosition = new Vector3(-65f, 0f, -65f);

    private void Start()
    {
        var registry = GetComponent<UnitPresentation>().Registry;
        int columns = Mathf.CeilToInt(Mathf.Sqrt(unitCount));

        for (int i = 0; i < unitCount; i++)
        {
            var position = new System.Numerics.Vector3(
                startingPosition.x + (i % columns) * spacing,
                startingPosition.y,
                startingPosition.z + (i / columns) * spacing);

            registry.Register(ownerId, position, currentHealth: 100, maxHealth: 100,
                movementSpeed: movementSpeed, collisionRadius: collisionRadius);
        }
    }
#endif
}
