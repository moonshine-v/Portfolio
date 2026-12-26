using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public class FirstPersonController : MonoBehaviour
{
    [Header("── Движение ──────────────────────────────")]

    [SerializeField]
    [Tooltip("Скорость ходьбы игрока в единицах Unity в секунду.")]
    [Range(1f, 10f)]
    private float _walkSpeed = 3.5f;

    [SerializeField]
    [Tooltip("Сила гравитации, прижимающей игрока к земле. " +
             "Увеличьте, если игрок 'всплывает' на склонах.")]
    [Range(5f, 30f)]
    private float _gravity = 18f;

    [Header("── Камера и мышь ──────────────────────────")]

    [SerializeField]
    [Tooltip("Дочерний объект с компонентом Camera. " +
             "Перетащите сюда объект CameraHolder или Main Camera из иерархии.")]
    private Transform _playerCamera;

    [SerializeField]
    [Tooltip("Чувствительность мыши. Чем выше — тем быстрее вращается камера.")]
    [Range(10f, 300f)]
    private float _mouseSensitivity = 80f;

    [SerializeField]
    [Tooltip("Максимальный угол взгляда вверх/вниз в градусах. " +
             "85° — физиологически реалистичный предел.")]
    [Range(60f, 89f)]
    private float _verticalLookLimit = 85f;

    [Header("── Покачивание камеры (Head Bobbing) ──────")]

    [SerializeField]
    [Tooltip("Включить или выключить эффект покачивания при ходьбе.")]
    private bool _enableHeadBob = true;

    [SerializeField]
    [Tooltip("Скорость цикла покачивания. " +
             "Подберите под анимационный ритм шагов персонажа.")]
    [Range(1f, 20f)]
    private float _bobFrequency = 8f;

    [SerializeField]
    [Tooltip("Амплитуда вертикального покачивания (вверх-вниз). " +
             "Маленькие значения (0.02–0.07) выглядят реалистично.")]
    [Range(0.001f, 0.15f)]
    private float _bobAmplitudeVertical = 0.04f;

    [SerializeField]
    [Tooltip("Амплитуда горизонтального покачивания (влево-вправо). " +
             "Обычно вдвое меньше вертикального для естественности.")]
    [Range(0.001f, 0.08f)]
    private float _bobAmplitudeHorizontal = 0.02f;

    [SerializeField]
    [Tooltip("Скорость возврата камеры в исходное положение при остановке. " +
             "Высокое значение = резкий возврат; низкое = плавное затухание.")]
    [Range(1f, 20f)]
    private float _bobReturnSpeed = 6f;

    private CharacterController _characterController;
    private float _verticalRotation = 0f;
    private float _verticalVelocity = 0f;
    private float _bobTimer = 0f;
    private Vector3 _cameraDefaultLocalPosition;

    private void Start()
    {
        _characterController = GetComponent<CharacterController>();
        _cameraDefaultLocalPosition = _playerCamera.localPosition;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        if (_playerCamera == null)
        {
            Debug.LogError("[FirstPersonController] Поле '_playerCamera' не назначено в инспекторе! " +
                           "Перетащите объект камеры в это поле.");
            enabled = false;
            return;
        }

        Debug.Log("[FirstPersonController] Контроллер инициализирован успешно.");
    }

    private void Update()
    {
        HandleMouseLook();
        HandleMovement();

        if (_enableHeadBob)
        {
            HandleHeadBob();
        }
    }

    private void HandleMouseLook()
    {
        float mouseX = Input.GetAxis("Mouse X") * _mouseSensitivity * Time.deltaTime;
        float mouseY = Input.GetAxis("Mouse Y") * _mouseSensitivity * Time.deltaTime;

        transform.rotation *= Quaternion.Euler(0f, mouseX, 0f);

        _verticalRotation -= mouseY;
        _verticalRotation = Mathf.Clamp(_verticalRotation, -_verticalLookLimit, _verticalLookLimit);

        _playerCamera.localRotation = Quaternion.Euler(_verticalRotation, 0f, 0f);
    }

    private void HandleMovement()
    {
        float inputX = Input.GetAxisRaw("Horizontal");
        float inputZ = Input.GetAxisRaw("Vertical");

        Vector3 moveDirection = (transform.right * inputX) + (transform.forward * inputZ);

        if (moveDirection.sqrMagnitude > 1f)
        {
            moveDirection.Normalize();
        }

        if (_characterController.isGrounded)
        {
            _verticalVelocity = -2f;
        }
        else
        {
            _verticalVelocity -= _gravity * Time.deltaTime;
        }

        moveDirection.y = _verticalVelocity;

        _characterController.Move(
            new Vector3(moveDirection.x * _walkSpeed, moveDirection.y, moveDirection.z * _walkSpeed)
            * Time.deltaTime
        );
    }

    private void HandleHeadBob()
    {
        bool isMoving = (Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.01f ||
                         Mathf.Abs(Input.GetAxisRaw("Vertical")) > 0.01f) &&
                         _characterController.isGrounded;

        if (isMoving)
        {
            _bobTimer += Time.deltaTime * _bobFrequency;

            Vector3 bobOffset = new Vector3(
                Mathf.Sin(_bobTimer / 2f) * _bobAmplitudeHorizontal,
                Mathf.Sin(_bobTimer)      * _bobAmplitudeVertical,
                0f
            );

            _playerCamera.localPosition = Vector3.Lerp(
                _playerCamera.localPosition,
                _cameraDefaultLocalPosition + bobOffset,
                Time.deltaTime * _bobFrequency * 2f
            );
        }
        else
        {
            _playerCamera.localPosition = Vector3.Lerp(
                _playerCamera.localPosition,
                _cameraDefaultLocalPosition,
                Time.deltaTime * _bobReturnSpeed
            );

            _bobTimer = Mathf.Lerp(_bobTimer, 0f, Time.deltaTime * _bobReturnSpeed);
        }
    }
}
