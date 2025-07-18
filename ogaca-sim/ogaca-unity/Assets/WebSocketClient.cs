using UnityEngine;
using WebSocketSharp;
using System;

public class WebSocketClient : MonoBehaviour
{
    private WebSocket ws;
    public Action<string> OnMessageReceived;
    public string ModuleName { get; set; }

    void Start()
    {
        ws = new WebSocket("ws://127.0.0.1:8765");
        ws.OnMessage += (sender, e) => OnMessageReceived?.Invoke(e.Data);
        ws.OnError += (sender, e) => Debug.LogError($"WebSocket Hatasý [{ModuleName}]: {e.Message}");
        ws.OnClose += (sender, e) => Debug.Log($"WebSocket Kapandý [{ModuleName}]: {e.Reason}");
        try
        {
            ws.Connect();
            Debug.Log($"WebSocket baðlandý [{ModuleName}]");
        }
        catch (Exception e)
        {
            Debug.LogError($"WebSocket baðlantý hatasý [{ModuleName}]: {e.Message}");
        }
    }

    public void SendMessage(string message)
    {
        if (ws != null && ws.IsAlive)
        {
            ws.Send(message);
            Debug.Log($"[GÖNDERÝLDÝ] {ModuleName}: {message}");
        }
        else
        {
            Debug.LogWarning($"[UYARI] WebSocket baðlý deðil [{ModuleName}]");
        }
    }

    void OnDestroy()
    {
        if (ws != null)
        {
            ws.Close();
            Debug.Log($"WebSocket kapatýldý [{ModuleName}]");
        }
    }
}