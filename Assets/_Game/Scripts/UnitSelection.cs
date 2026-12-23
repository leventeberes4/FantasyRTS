using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(UnitPresentation))]
[DefaultExecutionOrder(100)]
public sealed class UnitSelection : MonoBehaviour
{
    [SerializeField] private int localPlayerId = 1;
    [SerializeField] private LineRenderer indicator;
    [SerializeField, Min(1f)] private float dragThreshold = 6f;

    private UnitPresentation presentation;
    private readonly Dictionary<int, UnitVisual> selected = new Dictionary<int, UnitVisual>();
    private readonly List<int> stale = new List<int>();
    private readonly List<LineRenderer> rings = new List<LineRenderer>();
    private Vector2 start;
    private Vector2 pointer;
    private bool tracking;
    private bool dragging;

    public int LocalPlayerId => localPlayerId;
    public IReadOnlyCollection<int> SelectedUnitIds => selected.Keys;

    public int? SelectedUnitId
    {
        get
        {
            if (selected.Count == 1)
                foreach (int id in selected.Keys)
                    return id;
            return null;
        }
    }

    private Rect SelectionRect => Rect.MinMaxRect(Mathf.Min(start.x, pointer.x),
        Mathf.Min(start.y, pointer.y), Mathf.Max(start.x, pointer.x), Mathf.Max(start.y, pointer.y));

    private void Awake()
    {
        presentation = GetComponent<UnitPresentation>();
        indicator.enabled = false;
        rings.Add(indicator);
    }

    private void LateUpdate()
    {
        var mouse = Mouse.current;
        if (mouse != null)
        {
            var keyboard = Keyboard.current;
            bool add = keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
            HandlePointer(mouse.position.ReadValue(), mouse.leftButton.wasPressedThisFrame,
                mouse.leftButton.wasReleasedThisFrame, add);
        }

        RefreshIndicators();
    }

    private void HandlePointer(Vector2 position, bool pressed, bool released, bool add)
    {
        if (pressed)
        {
            tracking = true;
            dragging = false;
            start = position;
        }
        if (!tracking)
            return;

        pointer = position;
        dragging |= (pointer - start).sqrMagnitude >= dragThreshold * dragThreshold;
        if (!released)
            return;

        var view = Camera.main;
        if (view != null)
        {
            if (!add)
                selected.Clear();

            if (dragging)
                SelectBox(view, SelectionRect);
            else
                SelectAt(view, start);
        }
        CancelDrag();
    }

    private void SelectAt(Camera view, Vector2 position)
    {
        Ray ray = view.ScreenPointToRay(position);
        if (Physics.Raycast(ray, out var hit, view.farClipPlane, view.cullingMask, QueryTriggerInteraction.Collide))
        {
            var visual = hit.collider.GetComponentInParent<UnitVisual>();
            if (IsFriendly(visual))
                selected[visual.UnitId] = visual;
        }
    }

    private void SelectBox(Camera view, Rect box)
    {
        foreach (var visual in presentation.GetComponentsInChildren<UnitVisual>())
        {
            if (!IsFriendly(visual))
                continue;

            // The prefab root is at the feet. Project the capsule's center instead.
            Vector3 point = view.WorldToScreenPoint(visual.GetComponentInChildren<Renderer>().bounds.center);
            if (point.z >= view.nearClipPlane && point.z <= view.farClipPlane &&
                view.pixelRect.Contains(point) && box.Contains(point))
                selected[visual.UnitId] = visual;
        }
    }

    private bool IsFriendly(UnitVisual visual)
    {
        return visual != null && visual.transform.IsChildOf(transform)
            && presentation.Registry.TryGet(visual.UnitId, out var unit)
            && unit.OwnerId == localPlayerId;
    }

    private void RefreshIndicators()
    {
        stale.Clear();
        int count = 0;
        foreach (var pair in selected)
        {
            if (!IsFriendly(pair.Value))
            {
                stale.Add(pair.Key);
                continue;
            }

            if (count == rings.Count)
                rings.Add(Instantiate(indicator, indicator.transform.parent));

            var ring = rings[count++];
            ring.transform.position = pair.Value.transform.position + Vector3.up * 0.06f;
            ring.enabled = true;
        }

        foreach (int id in stale)
            selected.Remove(id);
        for (int i = count; i < rings.Count; i++)
            rings[i].enabled = false;
    }

    private void OnGUI()
    {
        if (!dragging || Event.current.type != EventType.Repaint)
            return;

        Rect box = SelectionRect;
        box.y = Screen.height - box.yMax;
        Color previous = GUI.color;
        GUI.color = new Color(0.25f, 1f, 0.25f, 0.15f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = new Color(0.25f, 1f, 0.25f);
        GUI.DrawTexture(new Rect(box.x, box.y, box.width, 1), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(box.x, box.yMax, box.width, 1), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(box.x, box.y, 1, box.height), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(box.xMax, box.y, 1, box.height), Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private void CancelDrag()
    {
        tracking = dragging = false;
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused)
            CancelDrag();
    }

    private void OnDisable()
    {
        CancelDrag();
        selected.Clear();
        foreach (var ring in rings)
            if (ring != null)
                ring.enabled = false;
    }

    private void OnDestroy()
    {
        for (int i = 1; i < rings.Count; i++)
            if (rings[i] != null)
                Destroy(rings[i].gameObject);
    }
}