using UnityEngine;

public class FrequencyObject : MonoBehaviour
{
    [Header("Принадлежность к миру")]

    [SerializeField]
    [Tooltip("Выберите частоту, на которой этот объект существует в мире.\n" +
             "Reality_88_3  — обычный мир\n" +
             "Echo_94_5     — мир эха\n" +
             "Anomaly_101_2 — мир аномалии")]
    private RadioFrequency _targetFrequency = RadioFrequency.Reality_88_3;

    [Header("Дополнительно")]

    [SerializeField]
    [Tooltip("Если включено — объект будет виден на ВСЕХ частотах, кроме выбранной. " +
             "Инвертирует логику видимости.")]
    private bool _invertVisibility = false;

    private void Start()
    {
        RadioManager.OnFrequencyChanged += HandleFrequencyChange;

        if (RadioManager.Instance != null)
        {
            ApplyVisibility(RadioManager.Instance.CurrentFrequency);
        }
        else
        {
            Debug.LogWarning($"[FrequencyObject] '{gameObject.name}': RadioManager не найден на сцене! " +
                             "Убедитесь, что RadioManager присутствует в иерархии.");
        }
    }

    private void OnDestroy()
    {
        RadioManager.OnFrequencyChanged -= HandleFrequencyChange;
    }

    private void OnDisable()
    {
        RadioManager.OnFrequencyChanged -= HandleFrequencyChange;
    }

    private void OnEnable()
    {
        RadioManager.OnFrequencyChanged += HandleFrequencyChange;

        if (RadioManager.Instance != null)
        {
            ApplyVisibility(RadioManager.Instance.CurrentFrequency);
        }
    }

    private void HandleFrequencyChange(RadioFrequency newFrequency)
    {
        ApplyVisibility(newFrequency);
    }

    private void ApplyVisibility(RadioFrequency activeFrequency)
    {
        bool isMyFrequency = (activeFrequency == _targetFrequency);
        bool shouldBeVisible = _invertVisibility ? !isMyFrequency : isMyFrequency;

        gameObject.SetActive(shouldBeVisible);
    }

    public RadioFrequency GetTargetFrequency()
    {
        return _targetFrequency;
    }

    public void SetTargetFrequency(RadioFrequency newFrequency)
    {
        _targetFrequency = newFrequency;

        if (RadioManager.Instance != null)
        {
            ApplyVisibility(RadioManager.Instance.CurrentFrequency);
        }
    }
}
