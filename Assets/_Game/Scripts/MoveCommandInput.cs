using FantasyRTS.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(UnitSelection), typeof(SimulationDriver))]
[DefaultExecutionOrder(200)]
public sealed class MoveCommandInput : MonoBehaviour
{
    [SerializeField] private Collider ground;
    private UnitSelection selection;
    private SimulationDriver simulation;

    private void Awake()
    {
        selection = GetComponent<UnitSelection>();
        simulation = GetComponent<SimulationDriver>();
    }

    private void LateUpdate()
    {
        var mouse = Mouse.current;
        if (mouse == null || !mouse.rightButton.wasPressedThisFrame || selection.SelectedUnitIds.Count == 0)
            return;

        var view = Camera.main;
        if (view == null || ground == null)
            return;

        Ray ray = view.ScreenPointToRay(mouse.position.ReadValue());
        if (!Physics.Raycast(ray, out var hit, view.farClipPlane, view.cullingMask, QueryTriggerInteraction.Ignore)
            || hit.collider != ground)
            return;

        var destination = new System.Numerics.Vector3(hit.point.x, hit.point.y, hit.point.z);
        simulation.Commands.TrySubmit(new MoveCommand(selection.LocalPlayerId, selection.SelectedUnitIds, destination));
    }
}
