using System.Collections.Generic;
using UnityEngine;

public class EmergencyLight : MonoBehaviour
{
    [Header("연결")]
    public Beacon targetBeacon;
    [Tooltip("LED 색을 따라 바뀌는 빛들 (여러 개 가능)")]
    public Light[] ledLights;
    [Tooltip("LED 머티리얼이 들어 있는 렌더러들 (여러 개 가능)")]
    public Renderer[] ledRenderers;
    [Tooltip("LED 머티리얼이 들어 있는 슬롯 번호 (MeshRenderer > Materials 의 Element 번호). 모든 LED 렌더러에 같은 번호를 쓴다")]
    public int ledMaterialIndex = 2;

    [Header("방 범위 (비상등 기준 로컬 좌표)")]
    [Tooltip("비상등에서 본 방 중심 위치. 문 위에 붙어 있으면 방 안쪽으로 민다")]
    public Vector3 roomCenter = Vector3.zero;
    [Tooltip("방의 가로, 높이, 세로")]
    public Vector3 roomSize = new Vector3(6f, 3f, 6f);

    [Header("색")]
    public Color lockedColor = Color.red;
    public Color activeColor = Color.green;

    [Header("소등 연출")]
    [Tooltip("배터리를 넣은 뒤 지지직이 시작되기까지 기다리는 시간 (초)")]
    public float flickerDelay = 1f;
    [Tooltip("지지직 거리는 시간 (초)")]
    public float flickerDuration = 0.6f;
    [Tooltip("꺼지기 직전 순간적으로 더하는 밝기")]
    public float spikeBoost = 0.5f;
    [Tooltip("번쩍한 뒤 완전히 꺼질 때까지 시간 (초)")]
    public float fadeDuration = 1.2f;

    [Header("빛나는 오브젝트 (천장 등, 다운라이트 등)")]
    [Tooltip("페이드 중 밝기가 이 비율 아래로 떨어지면 빛나는 오브젝트를 끈다 (0~1)")]
    [Range(0f, 1f)] public float emissiveOffAt = 0.4f;
    [Tooltip("이름에 이 글자가 들어간 오브젝트는 정전돼도 계속 빛난다 (포스터, 배터리로 켜지는 화재감지기 등)")]
    public string[] keepLitNames = { "Poster", "smoke_detector" };

    [Header("디버그 (Play 중 확인용)")]
    [Tooltip("시작할 때 찾은, 비콘이 켜지면 끌 방 조명들")]
    [SerializeField] List<Light> roomLights = new List<Light>();
    [Tooltip("시작할 때 찾은, 비콘이 켜지면 발광을 끌 렌더러들")]
    [SerializeField] List<Renderer> roomEmissives = new List<Renderer>();

    // roomEmissives 와 같은 순서로, 켜진 상태/꺼진 상태 머티리얼 배열을 미리 만들어 둔다
    readonly List<Material[]> emissiveOnMats = new List<Material[]>();
    readonly List<Material[]> emissiveOffMats = new List<Material[]>();
    bool emissivesLit = true;   // 지금 켜진 머티리얼인지 (같은 걸 매 프레임 다시 넣지 않게)

    // 발광 머티리얼 → 발광만 끈 복사본. 모든 비상등이 같이 써서 같은 머티리얼을 두 번 복사하지 않는다.
    static readonly Dictionary<Material, Material> offCopies = new Dictionary<Material, Material>();

    // Play 를 다시 누를 때 지난 판의 복사본 목록을 비운다 (Beacon.cs 의 ResetStatics 와 같은 방식)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => offCopies.Clear();

    // 각 방 조명의 원래 밝기 (roomLights 와 같은 순서). 지지직/페이드 계산의 기준.
    readonly List<float> baseIntensities = new List<float>();
    bool shutdownStarted;   // 연출이 두 번 돌지 않게

    /// <summary>
    /// 방 조명/발광을 영구히 붙잡는다 (BlackoutLock). 비콘 방 암전은 다시 켜지지 않으므로 Release 하지 않는다.
    /// → 추격 암전(ChaseBlackoutZone)이 복구되거나 자동으로 켜져도 이 방 조명은 꺼진 채로 남는다.
    /// </summary>
    void HoldRoom()
    {
        foreach (Light l in roomLights) BlackoutLock.Hold(this, l);
        foreach (Renderer r in roomEmissives) BlackoutLock.Hold(this, r);
    }

    void OnEnable()
    {
        Beacon.AnyActivated += HandleBeaconActivated;
    }

    void OnDisable()
    {
        Beacon.AnyActivated -= HandleBeaconActivated;
    }

    void Start()
    {
        // 시작 상태: 비콘이 아직 꺼져 있으면 빨강, 이미 켜져 있으면 초록
        Beacon mine = FindMyBeacon();
        if (mine == null)
            Debug.LogWarning($"[EmergencyLight] {name}: 방 범위 안에서 비콘을 못 찾았습니다. Target Beacon 을 연결하거나 노란 상자를 확인하세요.", this);

        CollectRoomLights();
        CollectRoomEmissives();

        bool alreadyOn = mine != null && mine.IsActivated;
        ApplyColor(alreadyOn ? activeColor : lockedColor);
        if (alreadyOn)
        {
            shutdownStarted = true;   // 이미 켜진 채로 시작하면 연출 없이 바로 소등
            TurnOffRoomLights();
        }
    }

    /// <summary>방 범위 안의 조명을 미리 모아 둔다. 내 LED 빛과 비콘 자체의 빛은 뺀다.</summary>
    void CollectRoomLights()
    {
        roomLights.Clear();
        baseIntensities.Clear();
        foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (ledLights != null && System.Array.IndexOf(ledLights, l) >= 0) continue;   // 내 LED 빛
            if (l.transform.IsChildOf(transform)) continue;                      // 비상등에 달린 다른 빛
            if (targetBeacon != null && l.transform.IsChildOf(targetBeacon.transform)) continue;   // 비콘 상태등
            if (l.type == LightType.Directional) continue;                       // 해/달 같은 전역 빛은 방 조명이 아님
            if (!IsInRoom(l.transform.position)) continue;

            roomLights.Add(l);
            baseIntensities.Add(l.intensity);
        }
    }

    /// <summary>모든 방 조명의 밝기를 원래 밝기 × multiplier (+ add) 로 맞춘다.</summary>
    void SetRoomLightLevel(float multiplier, float add = 0f)
    {
        for (int i = 0; i < roomLights.Count; i++)
        {
            if (roomLights[i] == null) continue;
            if (BlackoutLock.HeldByOther(this, roomLights[i])) continue;   // 추격 암전으로 이미 꺼진 조명은 깜빡이지 않는다
            roomLights[i].intensity = baseIntensities[i] * multiplier + add;
        }
    }

    /// <summary>대기 → 지지직 → 번쩍 → 페이드 아웃 → 소등 → LED 초록.</summary>
    System.Collections.IEnumerator ShutdownSequence()
    {
        // 1) 배터리를 넣고 잠깐 아무 일도 없다
        yield return new WaitForSeconds(flickerDelay);

        // 마지막 비콘이었다면 탈출 시퀀스(EscapeFx)가 맵 전체를 끈다 → 이 방만 따로 끄는 연출은 하지 않는다
        if (GameProgress.EscapeUnlocked)
        {
            ApplyColor(activeColor);
            yield break;
        }

        HoldRoom();   // 지금부터 이 방 조명은 비상등 몫 (영구 소등)

        // 2) 지지직: 짧은 간격으로 밝기를 무작위로 튀게 한다 (가끔은 거의 꺼짐)
        float t = 0f;
        while (t < flickerDuration)
        {
            float level = Random.value < 0.35f ? Random.Range(0f, 0.15f) : Random.Range(0.6f, 1.2f);
            SetRoomLightLevel(level);
            SetEmissivesLit(level > 0.3f);   // 빛이 거의 꺼진 순간에는 천장 등도 꺼진 모습

            float wait = Random.Range(0.03f, 0.09f);
            yield return new WaitForSeconds(wait);
            t += wait;
        }

        // 3) 번쩍: 원래 밝기 + spikeBoost 에서 시작해 0 까지 페이드 아웃
        t = 0f;
        while (t < fadeDuration)
        {
            float k = 1f - t / fadeDuration;            // 1 → 0
            SetRoomLightLevel(k, spikeBoost * k);
            SetEmissivesLit(k > emissiveOffAt);   // 일정 밝기 아래로 떨어지면 천장 등을 끈다
            t += Time.deltaTime;
            yield return null;                          // 다음 프레임까지 대기
        }

        // 4) 완전히 끄고, 비상 전원으로 전환된 것처럼 LED 를 초록으로
        TurnOffRoomLights();
        ApplyColor(activeColor);
    }

    void TurnOffRoomLights()
    {
        HoldRoom();
        foreach (Light l in roomLights)
            if (l != null) l.enabled = false;
        SetEmissivesLit(false);
    }

    /// <summary>
    /// 방 범위 안에서 빛나는(Emission) 머티리얼을 쓰는 렌더러를 모두 모은다.
    /// 천장 등, 다운라이트, 스퀘어 패널 등 종류와 이름에 상관없이 잡힌다.
    /// </summary>
    void CollectRoomEmissives()
    {
        roomEmissives.Clear();
        emissiveOnMats.Clear();
        emissiveOffMats.Clear();

        foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            // 빼야 하는 것: 비상등(내 것, 다른 방 것), 비콘, 들고 다니는 아이템(Rigidbody)
            if (r.GetComponentInParent<EmergencyLight>() != null) continue;
            if (r.GetComponentInParent<Beacon>() != null) continue;
            if (r.GetComponentInParent<Rigidbody>() != null) continue;
            if (ShouldKeepLit(r.name)) continue;
            if (!IsInRoom(r.transform.position)) continue;

            Material[] on = r.sharedMaterials;
            Material[] off = null;
            for (int i = 0; i < on.Length; i++)
            {
                if (!IsEmissive(on[i])) continue;
                if (off == null) off = (Material[])on.Clone();   // 빛나는 Element 가 하나라도 있을 때만 복사
                off[i] = GetOffCopy(on[i]);                       // 빛나는 Element 만 교체, 몸체는 그대로
            }
            if (off == null) continue;   // 빛나는 게 없는 렌더러

            roomEmissives.Add(r);
            emissiveOnMats.Add(on);
            emissiveOffMats.Add(off);
        }
    }

    bool ShouldKeepLit(string objectName)
    {
        foreach (string key in keepLitNames)
            if (!string.IsNullOrEmpty(key) && objectName.Contains(key)) return true;
        return false;
    }

    /// <summary>Emission 이 켜져 있고, 발광 색이 검정이 아닌 머티리얼인지.</summary>
    public static bool IsEmissive(Material m)
    {
        if (m == null || !m.HasProperty("_EmissionColor")) return false;
        if (!m.IsKeywordEnabled("_EMISSION")) return false;
        return m.GetColor("_EmissionColor").maxColorComponent > 0.01f;
    }

    /// <summary>원본과 똑같지만 발광만 꺼진 복사본. 한 번 만든 건 다시 쓴다.</summary>
    public static Material GetOffCopy(Material src)
    {
        if (offCopies.TryGetValue(src, out Material copy) && copy != null) return copy;

        copy = new Material(src) { name = src.name + " (off)" };
        copy.DisableKeyword("_EMISSION");
        copy.SetColor("_EmissionColor", Color.black);
        offCopies[src] = copy;
        return copy;
    }

    /// <summary>빛나는 오브젝트들을 켜진 머티리얼(true) 또는 발광 끈 머티리얼(false)로 바꾼다.</summary>
    void SetEmissivesLit(bool lit)
    {
        if (lit == emissivesLit) return;
        emissivesLit = lit;

        for (int i = 0; i < roomEmissives.Count; i++)
        {
            if (roomEmissives[i] == null) continue;
            if (lit && BlackoutLock.HeldByOther(this, roomEmissives[i])) continue;   // 추격 암전으로 꺼진 건 켜지 않는다
            roomEmissives[i].sharedMaterials = lit ? emissiveOnMats[i] : emissiveOffMats[i];
        }
    }

    /// <summary>
    /// 내 방 비콘을 정한다. Inspector 에 직접 연결했으면 그걸 쓰고,
    /// 비어 있으면 씬의 비콘 중 방 범위(노란 상자) 안에 있는 것을 찾는다.
    /// </summary>
    Beacon FindMyBeacon()
    {
        if (targetBeacon != null) return targetBeacon;

        foreach (Beacon b in FindObjectsByType<Beacon>(FindObjectsSortMode.None))
        {
            if (IsInRoom(b.transform.position))
            {
                targetBeacon = b;   // 찾았으면 기억해 두고 다음부터 다시 찾지 않는다
                return b;
            }
        }
        return null;
    }

    /// <summary>LED 빛과 LED 머티리얼 색을 한 번에 바꾼다.</summary>
    void ApplyColor(Color c)
    {
        // 1) 주변을 비추는 빛
        if (ledLights != null)
            foreach (Light l in ledLights)
                if (l != null) l.color = c;

        // 2) LED 부분 머티리얼
        if (ledRenderers == null) return;
        foreach (Renderer r in ledRenderers)
        {
            if (r == null) continue;   // 배열에 빈 칸이 있으면 건너뜀

            // .materials 는 이 렌더러 전용 복사본 배열을 돌려준다 (원본 M_EnergencyLED 는 그대로).
            Material[] mats = r.materials;
            if (ledMaterialIndex < 0 || ledMaterialIndex >= mats.Length)
            {
                Debug.LogWarning($"[EmergencyLight] {name}: {r.name} 에 Element {ledMaterialIndex} 이 없습니다.", r);
                continue;   // 번호가 틀린 렌더러만 건너뛰고 나머지는 계속
            }

            Material led = mats[ledMaterialIndex];
            led.SetColor("_BaseColor", c);       // 표면 색 (URP Lit)
            led.SetColor("_EmissionColor", c);   // 스스로 빛나는 색
        }
    }

    // 어떤 비콘이든 켜지면 모든 비상등에 이 함수가 불린다 → 내 방 비콘일 때만 반응
    void HandleBeaconActivated(Beacon beacon)
    {
        if (beacon != FindMyBeacon()) return;
        if (shutdownStarted) return;
        shutdownStarted = true;

        StartCoroutine(ShutdownSequence());
    }

    /// <summary>월드 위치가 이 비상등의 방 범위 안에 있으면 true.</summary>
    public bool IsInRoom(Vector3 worldPos)
    {
        // 월드 위치를 비상등 기준 로컬 위치로 바꾼 뒤 상자와 비교한다.
        // Gizmo 도 같은 로컬 기준으로 그리므로, 씬 뷰에 보이는 상자 = 판정 범위.
        Vector3 local = transform.InverseTransformPoint(worldPos);
        return new Bounds(roomCenter, roomSize).Contains(local);
    }

    // 선택했을 때만 씬 뷰에 방 범위를 그린다 (비콘 방이 여러 개라 항상 그리면 복잡해짐)
    void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;   // 비상등의 위치, 회전을 따라가게
        Gizmos.color = new Color(1f, 0.85f, 0f, 1f);
        Gizmos.DrawWireCube(roomCenter, roomSize);
        Gizmos.color = new Color(1f, 0.85f, 0f, 0.06f);
        Gizmos.DrawCube(roomCenter, roomSize);          // 옅게 채워서 범위를 알아보기 쉽게
    }
}
