
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public class DoorController : MonoBehaviour
{
    [Header("Door")]
    [SerializeField] private Transform movingDoor;

    [Header("Interaction")]
    [SerializeField] private BoxCollider interactionZone;
    [SerializeField] private Transform player;

    [Header("Animation")]
    [SerializeField] private float openHeight = 3.5f;

    [Min(0.1f)]
    [SerializeField] private float openDuration = 2f;

    private Vector3 closedPosition;
    private Vector3 openPosition;

    private bool isOpen = false;
    private float progress = 0f;

    private void Start()
    {
        if (movingDoor == null ||
            interactionZone == null ||
            player == null)
        {
            Debug.LogError("Door references are missing!", this);
            enabled = false;
            return;
        }

        closedPosition = movingDoor.localPosition;
        openPosition = closedPosition + Vector3.up * openHeight;
    }

    private void Update()
    {
        HandleInteraction();
        MoveDoor();
    }

    private void HandleInteraction()
    {
        if (Keyboard.current == null)
            return;

        if (!Keyboard.current.eKey.wasPressedThisFrame)
            return;

        if (IsPlayerInZone())
        {
            isOpen = !isOpen;
        }
    }

    private bool IsPlayerInZone()
    {
        Vector3 localPosition =
            interactionZone.transform.InverseTransformPoint(
                player.position
            ) - interactionZone.center;

        Vector3 halfSize = interactionZone.size * 0.5f;

        return Mathf.Abs(localPosition.x) <= halfSize.x &&
               Mathf.Abs(localPosition.y) <= halfSize.y &&
               Mathf.Abs(localPosition.z) <= halfSize.z;
    }

    private void MoveDoor()
    {
        float target = isOpen ? 1f : 0f;

        progress = Mathf.MoveTowards(
            progress,
            target,
            Time.deltaTime / openDuration
        );

        float smoothProgress =
            Mathf.SmoothStep(0f, 1f, progress);

        movingDoor.localPosition = Vector3.Lerp(
            closedPosition,
            openPosition,
            smoothProgress
        );
    }
}
