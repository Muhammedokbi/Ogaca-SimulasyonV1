using UnityEngine;

public class EngelSensor : MonoBehaviour
{
    void OnTriggerEnter(Collider other)
    {
        if (other.gameObject.CompareTag("Araba"))
        {
            Debug.Log("Araba engele çarptı (trigger).");
            StereoTcpClient tcp = FindObjectOfType<StereoTcpClient>();
            if (tcp != null)
            {
                tcp.EngelleCarpisti();
            }
        }
    }
}