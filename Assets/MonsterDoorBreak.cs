using UnityEngine;

public class MonsterDoorBreak : MonoBehaviour
{
    [Header("1. 원래 닫혀 있는 문 2개 (DoorFrame.006 안쪽)")]
    public GameObject closedLeftDoor;
    public GameObject closedRightDoor;

    [Header("2. 바닥에 눕혀두고 체크 꺼둔 복제 문 2개")]
    public GameObject brokenLeftDoor;
    public GameObject brokenRightDoor;

    [Header("3. 사운드 & 이펙트 (없으면 비워두기)")]
    public AudioSource slamSound;
    public ParticleSystem dustEffect;

    private bool isBroken = false;

    [ContextMenu("지금 문 부수기 테스트")]
    public void BreakDoor()
    {
        if (isBroken) return;
        isBroken = true;

        // 원래 닫힌 문 끄기 (콜라이더도 자동으로 같이 꺼짐)
        if (closedLeftDoor != null) closedLeftDoor.SetActive(false);
        if (closedRightDoor != null) closedRightDoor.SetActive(false);

        // 바닥에 눕혀둔 문 켜기
        if (brokenLeftDoor != null) brokenLeftDoor.SetActive(true);
        if (brokenRightDoor != null) brokenRightDoor.SetActive(true);

        if (slamSound != null) slamSound.Play();
        if (dustEffect != null) dustEffect.Play();
    }
}
