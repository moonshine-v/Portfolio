using System;
using UnityEngine;

public enum RadioFrequency
{
    Reality_88_3,
    Echo_94_5,
    Anomaly_101_2
}

public class RadioManager : MonoBehaviour
{
    public static RadioManager Instance { get; private set; }

    public static event Action<RadioFrequency> OnFrequencyChanged;

    [Header("Настройки чувствительности")]

    [SerializeField]
    [Tooltip("Минимальное значение прокрутки для регистрации смены частоты. " +
             "Увеличьте, если частота меняется слишком легко.")]
    private float _scrollThreshold = 0.1f;

    [Header("Диагностика (только чтение)")]

    [SerializeField]
    private RadioFrequency _currentFrequency = RadioFrequency.Reality_88_3;

    private RadioFrequency[] _frequencies;

    private int _currentIndex = 0;
    public RadioFrequency CurrentFrequency => _currentFrequency;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        _frequencies = new RadioFrequency[]
        {
            RadioFrequency.Reality_88_3,
            RadioFrequency.Echo_94_5,
            RadioFrequency.Anomaly_101_2
        };

        _currentFrequency = _frequencies[0];
        _currentIndex = 0;

        Debug.Log($"[RadioManager] Инициализирован. Стартовая частота: {_currentFrequency}");
    }

    private void Update()
    {
        HandleScrollInput();
    }

    private void HandleScrollInput()
    {
        float scroll = Input.GetAxis("Mouse ScrollWheel");

        if (Mathf.Abs(scroll) < _scrollThreshold)
        {
            return;
        }

        int direction = scroll > 0 ? 1 : -1;

        _currentIndex += direction;

        _currentIndex = (_currentIndex + _frequencies.Length) % _frequencies.Length;

        _currentFrequency = _frequencies[_currentIndex];

        Debug.Log($"[RadioManager] Смена частоты → {_currentFrequency}");

        OnFrequencyChanged?.Invoke(_currentFrequency);
    }
}
