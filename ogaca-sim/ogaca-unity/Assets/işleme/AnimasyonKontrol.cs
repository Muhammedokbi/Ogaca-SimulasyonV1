using UnityEngine;
using System.Collections;

public class AnimasyonKontrol : MonoBehaviour
{
    public Animator animator;

    void Start()
    {
        StartCoroutine(AnimasyonSirasi());
    }

    IEnumerator AnimasyonSirasi()
    {
        // İlk animasyonu başlat
        animator.Play("1");

        // Animasyon süresini bul ("1" adlı animasyon klip uzunluğu)
        float animSuresi = 0f;

        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip.name == "1")
            {
                animSuresi = clip.length;
                break;
            }
        }

        // Eğer bulamadıysa default 2 saniye beklesin
        if (animSuresi == 0f) animSuresi = 2f;

        // Bekleme
        yield return new WaitForSeconds(animSuresi + 1f); // 1 saniye ekstra

        // Sonraki animasyonu başlat
        animator.Play("3");
    }
}
