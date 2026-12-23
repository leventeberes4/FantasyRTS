using UnityEngine;

public sealed class UnitVisual : MonoBehaviour
{
    public int UnitId { get; private set; }

    internal void Bind(int unitId)
    {
        UnitId = unitId;
        gameObject.name = $"Unit {unitId}";
    }

    internal void ApplyPosition(System.Numerics.Vector3 position)
    {
        transform.position = new Vector3(position.X, position.Y, position.Z);
    }
}
