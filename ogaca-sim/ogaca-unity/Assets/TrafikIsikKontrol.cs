using UnityEngine;
using System.Collections;

public class TrafikIsikKontrol : MonoBehaviour
{
    public GameObject[] groupA; // 0: Red, 1: Yellow, 2: Green
    public GameObject[] groupB; // 0: Red, 1: Yellow, 2: Green

    public Material onMaterial;
    public Material offMaterial;

    public float redTime = 5f;
    public float greenTime = 5f;
    public float yellowTime = 2f;

    void Start()
    {
        StartCoroutine(ControlLights());
    }

    IEnumerator ControlLights()
    {
        while (true)
        {
            // 1. A kırmızı - B yeşil
            SetLight(groupA, 0); // A - Red
            SetLight(groupB, 2); // B - Green
            yield return new WaitForSeconds(redTime);

            // 2. A yeşil - B kırmızı
            SetLight(groupA, 2); // A - Green
            SetLight(groupB, 0); // B - Red
            yield return new WaitForSeconds(greenTime);

            // 3. A sarı - B sarı
            SetLight(groupA, 1); // A - Yellow
            SetLight(groupB, 1); // B - Yellow
            yield return new WaitForSeconds(yellowTime);
        }
    }

    void SetLight(GameObject[] group, int activeIndex)
    {
        for (int i = 0; i < group.Length; i++)
        {
            Renderer rend = group[i].GetComponent<Renderer>();
            rend.material = (i == activeIndex) ? onMaterial : offMaterial;
        }
    }
}
