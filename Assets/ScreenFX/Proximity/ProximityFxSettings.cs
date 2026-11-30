using UnityEngine;

/// <summary>
/// ② 근접 효과 설정. 가장 가까운 괴물과의 거리에 따라 비네트로 화면 주변부가 어두워진다.
/// Resources/ProximityFxSettings 에셋 값을 쓰며, 플레이 중 바꿔도 즉시 반영되고 플레이가 끝나도 유지된다.
/// </summary>
[CreateAssetMenu(fileName = "ProximityFxSettings", menuName = "Dead Signal/Screen FX/Proximity Settings")]
public class ProximityFxSettings : ScriptableObject
{
    [Tooltip("효과 켜기/끄기 (설정 메뉴 연결용)")]
    public bool effectEnabled = true;
    [Tooltip("HorrorLighting(10) 위, EyeDamage(50)/PlayerBlood(80) 아래")]
    public float volumePriority = 25f;

    [Header("거리 (직선거리, 벽 무시)")]
    [Tooltip("이 거리 안으로 들어오면 효과가 시작된다 (m)")]
    [Min(0f)] public float startDistance = 20f;
    [Tooltip("이 거리 이하에서 효과 최대 (m)")]
    [Min(0f)] public float maxDistance = 5f;
    [Tooltip("x: 0(시작 거리)~1(최대 거리), y: 효과 세기. 기본은 가까워질수록 급해지는 곡선")]
    public AnimationCurve response = new AnimationCurve(
        new Keyframe(0f, 0f, 0f, 0.4f), new Keyframe(1f, 1f, 1.8f, 0f));
    [Tooltip("세기가 따라가는 속도 (초당 0~1 변화량). 낮을수록 부드럽다")]
    [Min(0.01f)] public float followSpeed = 1.2f;

    [Header("비네트 (최대일 때 값, 기본 프리셋 intensity 0.42 / smoothness 0.5)")]
    [Range(0f, 1f)] public float vignetteIntensity = 0.62f;
    [Range(0.01f, 1f)] public float vignetteSmoothness = 0.6f;
    public Color vignetteColor = Color.black;

    [Header("디버그")]
    [Tooltip("화면 왼쪽 위에 거리/세기 표시")]
    public bool showDebug = false;

    const string ResourceName = "ProximityFxSettings";
    const string AssetPath = "Assets/ScreenFX/Proximity/Resources/ProximityFxSettings.asset";

    /// <summary>Resources 에셋을 불러온다. 에디터에서 없으면 기본값 에셋을 만들어 둔다.</summary>
    public static ProximityFxSettings Load()
    {
        var s = Resources.Load<ProximityFxSettings>(ResourceName);
        if (s != null) return s;
        s = CreateInstance<ProximityFxSettings>();
#if UNITY_EDITOR
        UnityEditor.AssetDatabase.CreateAsset(s, AssetPath);
        UnityEditor.AssetDatabase.SaveAssets();
#endif
        return s;
    }
}
