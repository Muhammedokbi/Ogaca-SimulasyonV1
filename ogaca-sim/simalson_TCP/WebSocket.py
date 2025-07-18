import asyncio
import websockets
import json
import logging

logging.basicConfig(level=logging.INFO, format='%(asctime)s - %(message)s')

connected_clients = {}  # {client_id: websocket}

async def handle_client(websocket, path):
    client_id = id(websocket)
    connected_clients[client_id] = websocket
    logging.info(f"Yeni istemci bağlandı: {client_id}")
    try:
        async for message in websocket:
            try:
                data = json.loads(message)
                sender = data.get("sender", "Unknown")
                logging.info(f"[MESAJ] {sender}: {data}")
                # Mesajı diğer istemcilere yönlendir
                for cid, client in connected_clients.items():
                    if cid != client_id:  # Göndericiye geri gönderme
                        await client.send(json.dumps(data))
            except json.JSONDecodeError:
                logging.error(f"Geçersiz JSON mesajı: {message}")
    except websockets.exceptions.ConnectionClosed:
        logging.info(f"İstemci bağlantısı koptu: {client_id}")
    finally:
        del connected_clients[client_id]
        logging.info(f"İstemci ayrıldı: {client_id}")

async def main():
    server = await websockets.serve(handle_client, "0.0.0.0", 8765)
    logging.info("WebSocket sunucusu başlatıldı: ws://0.0.0.0:8765")
    await server.wait_closed()

if __name__ == "__main__":
    asyncio.run(main())