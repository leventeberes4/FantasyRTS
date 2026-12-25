using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Camera))]
[DisallowMultipleComponent]
public sealed class RtsCamera : MonoBehaviour
{
    [SerializeField, Min(0f)] private float movementSpeed = 40f;

    [Header("Horizontal rotation")]
    [SerializeField, Min(0f)] private float degreesPerSecond = 90f;
    [SerializeField, Min(0f)] private float degreesPerPixel = 0.2f;

    [Header("Zoom distance to ground along view direction")]
    [SerializeField, Min(0.1f)] private float minZoom = 24f;
    [SerializeField, Min(0.1f)] private float maxZoom = 240f;
    [SerializeField, Min(0f)] private float zoomStep = 12f;

    [SerializeField, Min(0.01f)] private float zoomSmoothTime = 0.14f;
    [SerializeField, Min(0.01f)] private float dragSmoothTime = 0.07f;

    [Header("View center bounds on the ground (Y = 0)")]
    [SerializeField] private Vector2 xBounds = new Vector2(-100f, 100f);
    [SerializeField] private Vector2 zBounds = new Vector2(-100f, 100f);

    private Camera view;
    private float pitch;
    private float yaw;
    private Quaternion ViewRotation => Quaternion.Euler(pitch, yaw, 0f);
    private Vector3 center;
    private float distance;

    private float targetZoom;
    private float zoomVelocity;
    private Vector3 targetCenter;
    private Vector3 dragVelocity;
    private Vector2 lastPointer;
    private bool dragging;

    public void Focus(Vector3 point, float zoom)
    {
        center = targetCenter = point;
        distance = targetZoom = Mathf.Clamp(zoom, minZoom, maxZoom);
        zoomVelocity = 0;
        dragVelocity = Vector3.zero;
    }

    private void OnValidate()
    {
        maxZoom = Mathf.Max(minZoom, maxZoom);
        xBounds.y = Mathf.Max(xBounds.x, xBounds.y);
        zBounds.y = Mathf.Max(zBounds.x, zBounds.y);
    }

    private void Awake()
    {
        pitch = transform.eulerAngles.x;
        yaw = transform.eulerAngles.y;
        view = GetComponent<Camera>();
    }

    private void OnEnable()
    {
        Vector3 forward = ViewRotation * Vector3.forward;
        distance = -transform.position.y / forward.y;
        center = transform.position + forward * distance;
        center.y = 0f;
        targetCenter = center;
        targetZoom = Mathf.Clamp(distance, minZoom, maxZoom);
        zoomVelocity = 0f;
        dragVelocity = Vector3.zero;
        dragging = false;
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        bool middleHeld = mouse != null && mouse.middleButton.isPressed;
        bool rotating = middleHeld && keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed);
        Vector2 direction = Vector2.zero;
        if (keyboard != null)
        {
            float turn = keyboard.eKey.ReadValue() - keyboard.qKey.ReadValue();
            yaw += turn * degreesPerSecond * Time.deltaTime;
            direction.x = keyboard.dKey.ReadValue() - keyboard.aKey.ReadValue();
            direction.y = keyboard.wKey.ReadValue() - keyboard.sKey.ReadValue();
        }

        if (rotating)
            yaw += mouse.delta.ReadValue().x * degreesPerPixel;

        yaw = Mathf.Repeat(yaw, 360f);
        transform.rotation = ViewRotation;

        float scroll = mouse?.scroll.ReadValue().y ?? 0f;
        targetZoom = Mathf.Clamp(targetZoom - (scroll == 0f ? 0f : Mathf.Sign(scroll) * zoomStep), minZoom, maxZoom);
        distance = Mathf.Clamp(Mathf.SmoothDamp(distance, targetZoom, ref zoomVelocity, zoomSmoothTime), minZoom, maxZoom);

        bool held = middleHeld && !rotating;
        if (held)
        {
            Vector2 pointer = mouse.position.ReadValue();
            if (dragging)
                targetCenter += GroundPoint(lastPointer) - GroundPoint(pointer);
            lastPointer = pointer;
        }
        dragging = held;

        // Apply keyboard input immediately to both positions so only dragging eases.
        Vector3 input = new Vector3(direction.x, 0f, direction.y).normalized;
        Vector3 movement = Quaternion.Euler(0f, yaw, 0f) * input * (movementSpeed * Time.deltaTime);
        targetCenter = ClampPosition(targetCenter + movement);
        Vector3 current = ClampPosition(center + movement);
        center = ClampPosition(Vector3.SmoothDamp(current, targetCenter, ref dragVelocity, dragSmoothTime));
        transform.position = center - transform.forward * distance;
    }

    private void LateUpdate()
    {
        // Keep the scene's viewing angle through the end of the frame.
        transform.rotation = ViewRotation;
    }

    private Vector3 GroundPoint(Vector2 pointer)
    {
        Ray ray = view.ScreenPointToRay(pointer);
        return ray.GetPoint(-ray.origin.y / ray.direction.y);
    }

    private Vector3 ClampPosition(Vector3 position)
    {
        position.x = Mathf.Clamp(position.x, xBounds.x, xBounds.y);
        position.z = Mathf.Clamp(position.z, zBounds.x, zBounds.y);
        return position;
    }
}
