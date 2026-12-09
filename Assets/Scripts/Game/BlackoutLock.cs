using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 여러 암전(ChaseBlackoutZone, EmergencyLight)이 같은 조명/발광 오브젝트를 건드릴 때의 규칙:
/// "그 조명을 끄고 있는 암전이 하나라도 남아 있으면 꺼진 채로 둔다."
///  - 암전은 끄기 시작할 때 Hold, 다시 켤 때 Release 한다 (비콘 방 암전은 Release 하지 않음 = 영구).
///  - 켜거나 밝기를 올리기 전에 HeldByOther 를 확인해서, 다른 암전이 잡고 있는 것은 건너뛴다.
/// </summary>
public static class BlackoutLock
{
    // 조명/렌더러 → 그것을 꺼 두고 있는 암전들
    static readonly Dictionary<Object, HashSet<Object>> holders = new Dictionary<Object, HashSet<Object>>();

    // Play 를 다시 누를 때 지난 판 기록을 비운다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => holders.Clear();

    public static void Hold(Object owner, Object target)
    {
        if (target == null) return;
        if (!holders.TryGetValue(target, out var set)) holders[target] = set = new HashSet<Object>();
        set.Add(owner);
    }

    public static void Release(Object owner, Object target)
    {
        if (target == null || !holders.TryGetValue(target, out var set)) return;
        set.Remove(owner);
        if (set.Count == 0) holders.Remove(target);
    }

    /// <summary>owner 말고 다른 암전이 target 을 꺼 두고 있는가.</summary>
    public static bool HeldByOther(Object owner, Object target)
    {
        if (target == null || !holders.TryGetValue(target, out var set)) return false;
        foreach (var o in set) if (o != owner) return true;
        return false;
    }
}
