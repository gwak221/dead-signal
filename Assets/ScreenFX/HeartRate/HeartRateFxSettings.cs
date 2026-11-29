using UnityEngine;

/// <summary>
/// ④ 심박 효과 설정. 심박수(BPM)가 안정 → 최대로 오를수록 터널 시야 + 미세한 흐림이 강해진다.
/// Resources/HeartRateFxSettings 에셋 값을 쓰며, 플레이 중 바꿔도 즉시 반영되고 플레이가 끝나도 유지된다.
/// </summary>
[CreateAssetMenu(fileName = "HeartRateFxSettings", menuName = "Dead Signal/Screen FX/Heart Rate Settings")]
public class HeartRateFxSettings : ScriptableObject
{
    [Tooltip("효과 켜기/끄기 (설정 메뉴 연결용)")]
    public bool effectEnabled = true;
    [Tooltip("흐림 Volume 우선순위. HorrorLighting(10) 위, EyeDamage(50)/PlayerBlood(80) 아래")]
    public float volumePriority = 35f;

    [Header("심박 → 세기")]
    [Tooltip("x: 0(안정 BPM)~1(최대 BPM), y: 효과 세기. 기본은 높은 BPM 쪽에서 급해지는 곡선")]
    public AnimationCurve response = new AnimationCurve(
        new Keyframe(0f, 0f, 0f, 0f), new Keyframe(0.35f, 0.08f), new Keyframe(1f, 1f, 2f, 0f));
    [Tooltip("세기가 따라가는 속도 (초당 0~1 변화량)")]
    [Min(0.01f)] public float followSpeed = 0.8f;

    [Header("터널 시야 (화면 가장자리부터 좁아지는 어둠)")]
    [Tooltip("최대일 때 어둠의 진하기")]
    [Range(0f, 1f)] public float tunnelOpacity = 0.85f;
    [Tooltip("최대일 때 시야 크기. 1 = 화면 가장자리만, 작을수록 안쪽까지 좁아진다")]
    [Range(0.4f, 1f)] public float tunnelScaleAtMax = 0.7f;
    [Tooltip("어둠이 시작되는 반지름 (화면 반폭 = 1). 작을수록 중심 가까이까지 어둡다")]
    [Range(0.1f, 1.5f)] public float tunnelInner = 0.55f;
    [Tooltip("완전히 어두워지는 반지름 (화면 반폭 = 1)")]
    [Range(0.2f, 2f)] public float tunnelOuter = 1.15f;
    public Color tunnelColor = Color.black;
    [Tooltip("심장 박동에 맞춰 터널이 조이는 폭 (0 = 박동 없음)")]
    [Range(0f, 0.3f)] public float beatPulse = 0.08f;
    [Tooltip("HUD(0) 아래에 그리기 위한 캔버스 순서. 아이템 효과(-100)보다 아래")]
    public int sortingOrder = -120;

    [Header("미세한 흐림 (Depth of Field, Gaussian)")]
    [Tooltip("흐림 세기 배율. 0 = 흐림 없음")]
    [Range(0f, 1f)] public float blurStrength = 1f;
    [Tooltip("최대일 때 이 거리(m)부터 흐려지기 시작")]
    [Min(0f)] public float blurStart = 2f;
    [Tooltip("최대일 때 이 거리(m)에서 가장 흐림")]
    [Min(0f)] public float blurEnd = 12f;
    [Tooltip("최대 흐림 반경. 작을수록 미세하다")]
    [Range(0.5f, 1.5f)] public float blurMaxRadius = 0.6f;

    [Header("디버그")]
    [Tooltip("화면 왼쪽 위에 BPM/세기 표시")]
    public bool showDebug = false;

    const string ResourceName = "HeartRateFxSettings";
    const string AssetPath = "Assets/ScreenFX/HeartRate/Resources/HeartRateFxSettings.asset";

    /// <summary>Resources 에셋을 불러온다. 에디터에서 없으면 기본값 에셋을 만들어 둔다.</summary>
    public static HeartRateFxSettings Load()
    {
        var s = Resources.Load<HeartRateFxSettings>(ResourceName);
        if (s != null) return s;
        s = CreateInstance<HeartRateFxSettings>();
#if UNITY_EDITOR
        UnityEditor.AssetDatabase.CreateAsset(s, AssetPath);
        UnityEditor.AssetDatabase.SaveAssets();
#endif
        return s;
    }
}
