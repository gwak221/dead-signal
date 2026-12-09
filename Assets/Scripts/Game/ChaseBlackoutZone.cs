using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 추격 경로 유도용 1회성 암전 구역.
/// 플레이어가 이 오브젝트의 Trigger 콜라이더에 들어오면, 암전 범위(노란 상자) 안의 조명과 발광 머티리얼을
/// 깜빡임 → 서서히 소등한다. 전기 패널(BlackoutBreaker)을 열고 F 를 누르거나 자동 복구 시간이 지나면
/// 깜빡임 → 확 점등으로 되돌린다. 트리거는 한 번만 동작한다.
///
/// 사용법: 빈 오브젝트에 이 컴포넌트를 붙이면 BoxCollider(Trigger)가 같이 붙는다.
///  - BoxCollider 크기 = 플레이어가 밟으면 발동하는 영역 (초록 상자)
///  - Blackout Boxes = 불이 꺼질 영역들 (노란 상자, 이 오브젝트 기준 로컬, 여러 개 가능)
///  - 노란 상자 안에 있는, BlackoutBreaker 가 붙은 elec_panel 은 이 오브젝트를 Zone Objects 에 자동으로 넣는다.
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class ChaseBlackoutZone : MonoBehaviour
{
    [System.Serializable]
    public struct BlackoutBox
    {
        public Vector3 center;
        public Vector3 size;
    }

    [Header("암전 범위 (이 오브젝트 기준 로컬 좌표, 여러 개 가능)")]
    [Tooltip("하나라도 안에 들어간 조명/발광 오브젝트가 꺼진다. + 로 상자를 추가")]
    public BlackoutBox[] blackoutBoxes =
    {
        new BlackoutBox { center = Vector3.zero, size = new Vector3(10f, 4f, 10f) }
    };
    [Tooltip("이름에 이 글자가 들어간 오브젝트는 암전돼도 계속 빛난다 (포스터, 비상구 표시 등)")]
    public string[] keepLitNames = { "Poster", "smoke_detector", "Exit" };

    [Header("자동 복구")]
    [Tooltip("발동 후 이 시간(초)이 지나면 전기 패널을 쓰지 않아도 다시 켜진다. 0 이면 패널로만 복구")]
    [Min(0f)] public float restoreAfterSeconds = 180f;

    [Header("꺼질 때: 깜빡임 → 서서히 소등")]
    public float offFlickerDuration = 0.8f;
    public float offFadeDuration = 1.5f;

    [Header("켜질 때: 깜빡임 → 확 점등")]
    public float onFlickerDuration = 0.7f;

    [Header("빛나는 오브젝트 (천장 등 머티리얼)")]
    [Tooltip("밝기가 이 비율 아래로 떨어지면 발광 머티리얼을 끈다")]
    [Range(0f, 1f)] public float emissiveOffAt = 0.4f;

    [Header("디버그 (Play 중 확인용)")]
    [SerializeField] bool triggered;
    [SerializeField] List<Light> lights = new List<Light>();
    [SerializeField] List<Renderer> emissives = new List<Renderer>();

    readonly List<float> baseIntensities = new List<float>();
    readonly List<Material[]> emissiveOnMats = new List<Material[]>();
    readonly List<Material[]> emissiveOffMats = new List<Material[]>();
    bool emissivesLit = true;

    bool dark;              // 발동 ~ 복구 시작 전까지 true
    bool restoreRequested;  // 전기 패널에서 F 를 눌렀다

    /// <summary>암전 중(복구 대기)인가. 전기 패널 프롬프트 표시용.</summary>
    public bool IsDark => dark && !restoreRequested && !GameProgress.EscapeUnlocked;

    /// <summary>전기 패널에서 호출: 꺼지는 중이면 다 꺼진 뒤 바로 다시 켠다.</summary>
    public void RequestRestore()
    {
        if (IsDark) restoreRequested = true;
    }

    // 노란 상자를 고치면 범위 안 패널(BlackoutBreaker)이 이 구역을 다시 찾게 한다
    void OnValidate() => BlackoutBreaker.RefreshAllInEditor();

    void Reset()
    {
        GetComponent<BoxCollider>().isTrigger = true;
        gameObject.layer = 2;   // Ignore Raycast
    }

    void Awake()
    {
        GetComponent<BoxCollider>().isTrigger = true;
        // 상호작용 Raycast 는 Trigger 에도 맞는다 → 큰 발동 상자가 너머의 문/아이템 조준을 가리지 않게
        gameObject.layer = 2;   // Ignore Raycast
    }

    void OnTriggerEnter(Collider other)
    {
        if (triggered) return;
        if (GameProgress.IsEnded || GhostState.Active) return;
        var player = other.GetComponentInParent<FirstPersonController>();
        if (player == null) return;

        triggered = true;
        dark = true;
        StartCoroutine(Run(player.transform));
    }

    IEnumerator Run(Transform player)
    {
        Collect(player);
        foreach (Light l in lights) BlackoutLock.Hold(this, l);
        foreach (Renderer r in emissives) BlackoutLock.Hold(this, r);
        float start = Time.time;

        // 1) 깜빡임 → 서서히 소등
        yield return FlickerOff();

        // 2) 전기 패널에서 F 를 누르거나, 자동 복구 시간이 지날 때까지 대기
        while (!restoreRequested)
        {
            if (restoreAfterSeconds > 0f && Time.time - start >= restoreAfterSeconds) break;
            yield return null;
        }
        dark = false;

        // 마지막 비콘 이후에는 탈출 연출이 맵 전체를 끄므로 다시 켜지 않는다
        if (GameProgress.EscapeUnlocked || GameProgress.IsEnded) yield break;

        // 3) 깜빡임 → 확 점등. 내 몫은 놓는다 → 비콘 방 암전이 잡고 있는 조명은 꺼진 채로 남는다
        foreach (Light l in lights) BlackoutLock.Release(this, l);
        foreach (Renderer r in emissives) BlackoutLock.Release(this, r);
        yield return FlickerOn();
    }

    IEnumerator FlickerOff()
    {
        float t = 0f;
        while (t < offFlickerDuration)
        {
            // 진행될수록 꺼져 있는 순간이 잦아진다
            float darkChance = Mathf.Lerp(0.25f, 0.6f, t / offFlickerDuration);
            float level = Random.value < darkChance ? Random.Range(0f, 0.12f) : Random.Range(0.6f, 1.1f);
            SetLevel(level);
            float wait = Random.Range(0.03f, 0.1f);
            yield return new WaitForSeconds(wait);
            t += wait;
        }

        t = 0f;
        while (t < offFadeDuration)
        {
            float k = 1f - t / offFadeDuration;      // 1 → 0
            SetLevel(k * k);                         // 끝으로 갈수록 천천히 사그라든다
            t += Time.deltaTime;
            yield return null;
        }

        foreach (Light l in lights) if (l != null) l.enabled = false;
        SetEmissivesLit(false);
    }

    IEnumerator FlickerOn()
    {
        foreach (Light l in lights)
            if (l != null && !BlackoutLock.HeldByOther(this, l)) l.enabled = true;
        SetLevel(0f);

        float t = 0f;
        while (t < onFlickerDuration)
        {
            // 진행될수록 켜져 있는 순간이 잦아진다
            float litChance = Mathf.Lerp(0.3f, 0.7f, t / onFlickerDuration);
            float level = Random.value < litChance ? Random.Range(0.5f, 1f) : Random.Range(0f, 0.08f);
            SetLevel(level);
            float wait = Random.Range(0.04f, 0.12f);
            yield return new WaitForSeconds(wait);
            t += wait;
        }

        SetLevel(1f);   // 확 켜짐
    }

    void SetLevel(float k)
    {
        for (int i = 0; i < lights.Count; i++)
            if (lights[i] != null && !BlackoutLock.HeldByOther(this, lights[i]))
                lights[i].intensity = baseIntensities[i] * k;
        SetEmissivesLit(k > emissiveOffAt);
    }

    // ───────────────────────── 범위 안 조명/발광 수집 ─────────────────────────

    void Collect(Transform player)
    {
        lights.Clear();
        baseIntensities.Clear();
        foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (!l.enabled || l.type == LightType.Directional) continue;
            if (BlackoutLock.HeldByOther(this, l)) continue;                 // 비콘 방 암전이 끄는 중/끈 조명
            if (l.transform.IsChildOf(player)) continue;                    // 플레이어 손전등
            if (l.GetComponentInParent<Rigidbody>() != null) continue;      // 바닥에 놓인 아이템 빛
            if (l.GetComponentInParent<EmergencyLight>() != null) continue; // 비상등 LED
            if (l.GetComponentInParent<Beacon>() != null) continue;         // 비콘 상태등
            if (!IsInBlackout(l.transform.position)) continue;

            lights.Add(l);
            baseIntensities.Add(l.intensity);
        }

        emissives.Clear();
        emissiveOnMats.Clear();
        emissiveOffMats.Clear();
        foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (r.transform.IsChildOf(player)) continue;
            if (r.GetComponentInParent<EmergencyLight>() != null) continue;
            if (r.GetComponentInParent<Beacon>() != null) continue;
            if (r.GetComponentInParent<Rigidbody>() != null) continue;
            if (ShouldKeepLit(r.name)) continue;
            if (BlackoutLock.HeldByOther(this, r)) continue;
            if (!IsInBlackout(r.transform.position)) continue;

            Material[] on = r.sharedMaterials;
            Material[] off = null;
            for (int i = 0; i < on.Length; i++)
            {
                if (!EmergencyLight.IsEmissive(on[i])) continue;
                if (off == null) off = (Material[])on.Clone();
                off[i] = EmergencyLight.GetOffCopy(on[i]);
            }
            if (off == null) continue;

            emissives.Add(r);
            emissiveOnMats.Add(on);
            emissiveOffMats.Add(off);
        }
        emissivesLit = true;
    }

    bool ShouldKeepLit(string objectName)
    {
        foreach (string key in keepLitNames)
            if (!string.IsNullOrEmpty(key) && objectName.Contains(key)) return true;
        return false;
    }

    void SetEmissivesLit(bool lit)
    {
        if (lit == emissivesLit) return;
        emissivesLit = lit;
        for (int i = 0; i < emissives.Count; i++)
            if (emissives[i] != null && !(lit && BlackoutLock.HeldByOther(this, emissives[i])))
                emissives[i].sharedMaterials = lit ? emissiveOnMats[i] : emissiveOffMats[i];
    }

    public bool IsInBlackout(Vector3 worldPos)
    {
        if (blackoutBoxes == null) return false;
        Vector3 local = transform.InverseTransformPoint(worldPos);
        foreach (var b in blackoutBoxes)
            if (new Bounds(b.center, b.size).Contains(local)) return true;
        return false;
    }

    void OnDrawGizmos()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        var box = GetComponent<BoxCollider>();
        if (box != null)
        {
            Gizmos.color = new Color(0.2f, 1f, 0.3f, triggered ? 0.3f : 1f);
            Gizmos.DrawWireCube(box.center, box.size);   // 발동 영역
        }
        if (blackoutBoxes == null) return;
        foreach (var b in blackoutBoxes)   // 암전 범위
        {
            Gizmos.color = new Color(1f, 0.85f, 0f, 1f);
            Gizmos.DrawWireCube(b.center, b.size);
            Gizmos.color = new Color(1f, 0.85f, 0f, 0.05f);
            Gizmos.DrawCube(b.center, b.size);
        }
    }
}
