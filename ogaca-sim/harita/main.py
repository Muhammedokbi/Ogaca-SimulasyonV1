import pygame
import socket
import cv2
import numpy as np
import time
import logging
import math
from pygame import Surface
from pygame.gfxdraw import filled_polygon
import copy

logging.basicConfig(filename='debug.log', level=logging.DEBUG, 
                    format='%(asctime)s - %(levelname)s - %(message)s')

class Config:
    HOST = '127.0.0.1'
    PORT = 5000
    WINDOW_WIDTH = 800
    WINDOW_HEIGHT = 600
    UNITY_X_MIN = -500
    UNITY_X_MAX = 500
    UNITY_Z_MIN = -500
    UNITY_Z_MAX = 500
    GRID_SIZE = 12
    RECONNECT_INTERVAL = 2
    PATH_UPDATE_INTERVAL = 0.5
    THINKING_TIME = 0.2
    AVOIDANCE_RADIUS = 2
    BLOCK_PATH_WIDTH = 10
    STOP_TIMEOUT = 10
    NOTIFICATION_DEFAULT_DURATION = 5.0
    NOTIFICATION_DEFAULT_FADE_TIME = 0.5
    PAUSE_ON_OBSTACLE = 2
    OBSTACLE_DISPLAY_TIMEOUT = 5.0
    BACKWARD_MOVEMENT_DISTANCE = 3
    FORWARD_OFFSET = 20
    MIN_FORWARD_STEP = 10
    LEFT_TURN_STEPS = 3

class NotificationManager:
    def __init__(self, font, screen_width, max_notifications=3):
        self.font = font
        self.screen_width = screen_width
        self.max_notifications = max_notifications
        self.messages = []

    def add_message(self, message, priority=0, duration=5.0, fade_time=0.5):
        self.messages.append((message, time.time(), priority, duration, fade_time))
        logging.debug(f"Bildirim eklendi: {message}, Öncelik: {priority}, Süre: {duration}, Fade: {fade_time}")
        print(f"[BİLGİ] Bildirim eklendi: {message}")
        if len(self.messages) > self.max_notifications:
            lowest_priority = min(self.messages, key=lambda x: x[2])
            self.messages.remove(lowest_priority)

    def draw(self, screen, current_time):
        panel_width, panel_height = 200, 40
        panel_x, panel_y = self.screen_width - panel_width - 10, 10
        sorted_messages = sorted(self.messages, key=lambda x: x[2], reverse=True)

        for i, (message, timer, _, duration, fade_time) in enumerate(sorted_messages[:self.max_notifications]):
            elapsed = current_time - timer
            if elapsed > duration:
                self.messages.remove((message, timer, _, duration, fade_time))
                continue

            alpha = 255
            if elapsed < fade_time:
                alpha = int(255 * (elapsed / fade_time))
            elif elapsed > duration - fade_time:
                alpha = int(255 * (duration - elapsed) / fade_time)
            alpha = max(0, min(255, alpha))

            panel_surface = pygame.Surface((panel_width, panel_height), pygame.SRCALPHA)
            panel_surface.fill((50, 50, 50, alpha))
            pygame.draw.rect(panel_surface, (255, 255, 255, alpha), (0, 0, panel_width, panel_height), 2, border_radius=8)
            text_surface = self.font.render(message, True, (255, 255, 255, alpha))
            shadow_surface = self.font.render(message, True, (0, 0, 0, alpha))
            panel_surface.blit(shadow_surface, (8, 14))
            panel_surface.blit(text_surface, (6, 12))
            screen.blit(panel_surface, (panel_x, panel_y + i * (panel_height + 5)))

def smooth_path_with_bezier(path_pixels, num_points=20):
    if len(path_pixels) < 2:
        return path_pixels
    smoothed_path = []
    for i in range(len(path_pixels) - 1):
        p0 = path_pixels[i]
        p1 = path_pixels[i + 1]
        if i == 0:
            smoothed_path.append(p0)
        for t in range(1, num_points):
            t = t / num_points
            x = (1 - t) * p0[0] + t * p1[0]
            y = (1 - t) * p0[1] + t * p1[1]
            smoothed_path.append((x, y))
    smoothed_path.append(path_pixels[-1])
    logging.debug(f"Yumuşatılmış yol: {len(smoothed_path)} nokta")
    return smoothed_path

def straight_path_with_left_up(start_pixel, goal_pixel, grid, road_mask, step_size=12, forward_x=None, forward_z=None, is_obstacle_avoidance=False):
    path_pixels = []
    start_x, start_y = start_pixel
    goal_x, goal_y = goal_pixel
    rows, cols = len(grid), len(grid[0])

    grid_start_x, grid_start_y = start_x // Config.GRID_SIZE, start_y // Config.GRID_SIZE
    grid_goal_x, grid_goal_y = goal_x // Config.GRID_SIZE, goal_y // Config.GRID_SIZE

    if not (0 <= grid_start_y < rows and 0 <= grid_start_x < cols and
            0 <= grid_goal_y < rows and 0 <= grid_goal_x < cols):
        logging.warning(f"Başlangıç veya hedef grid dışında: Başlangıç=({grid_start_x}, {grid_start_y}), Hedef=({grid_goal_x}, {grid_goal_y})")
        print(f"[HATA] Başlangıç veya hedef grid dışında: Başlangıç=({grid_start_x}, {grid_start_y}), Hedef=({grid_goal_x}, {grid_goal_y})")
        return []

    current_x, current_y = start_x, start_y
    path_pixels.append((current_x, current_y))

    if is_obstacle_avoidance and forward_x is not None and forward_z is not None:
        forward_x, forward_z = normalize_vector(forward_x, forward_z)
        angle = math.atan2(forward_z, forward_x)
        left_angle = angle + math.pi / 2
        for step in range(Config.LEFT_TURN_STEPS):
            new_x = current_x + math.cos(left_angle) * step_size
            new_y = current_y - math.sin(left_angle) * step_size
            if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
                road_mask[int(new_y), int(new_x)] > 0 and 
                grid[int(new_y // Config.GRID_SIZE)][int(new_x // Config.GRID_SIZE)] == 1):
                current_x, current_y = new_x, new_y
                path_pixels.append((current_x, current_y))
                logging.debug(f"Sola dönüş adımı {step + 1}: ({current_x}, {current_y})")
            else:
                logging.debug(f"Sola dönüş adımı {step + 1} yol dışı: ({new_x}, {new_y})")
                break

    while True:
        dx = goal_x - current_x
        dy = goal_y - current_y

        if abs(dx) <= step_size and abs(dy) <= step_size:
            if (goal_x, goal_y) not in path_pixels:
                path_pixels.append((goal_x, goal_y))
            break

        if dy < 0:
            step_y = max(-step_size, dy)
            new_y = current_y + step_y
            new_x = current_x
            if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
                road_mask[int(new_y), int(new_x)] > 0 and 
                grid[int(new_y // Config.GRID_SIZE)][int(new_x // Config.GRID_SIZE)] == 1):
                current_y = new_y
                if not path_pixels or distance(path_pixels[-1], (current_x, current_y)) >= 10:
                    path_pixels.append((current_x, current_y))
                logging.debug(f"Yukarı hareket: ({current_x}, {current_y})")
                continue

        if dx < 0:
            step_x = max(-step_size, dx)
            new_x = current_x + step_x
            new_y = current_y
            if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
                road_mask[int(new_y), int(new_x)] > 0 and 
                grid[int(new_y // Config.GRID_SIZE)][int(new_x // Config.GRID_SIZE)] == 1):
                current_x = new_x
                if not path_pixels or distance(path_pixels[-1], (current_x, current_y)) >= 10:
                    path_pixels.append((current_x, current_y))
                logging.debug(f"Sola hareket: ({current_x}, {current_y})")
                continue

        if dy < 0:
            step_y = max(-step_size, dy)
            new_y = current_y + step_y
            new_x = current_x
            if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
                road_mask[int(new_y), int(new_x)] > 0 and 
                grid[int(new_y // Config.GRID_SIZE)][int(new_x // Config.GRID_SIZE)] == 1):
                current_y = new_y
                if not path_pixels or distance(path_pixels[-1], (current_x, current_y)) >= 10:
                    path_pixels.append((current_x, current_y))
                logging.debug(f"Tekrar yukarı: ({current_x}, {current_y})")
                continue

        if dx < 0:
            step_x = max(-step_size, dx)
            new_x = current_x + step_x
            new_y = current_y
            if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
                road_mask[int(new_y), int(new_x)] > 0 and 
                grid[int(new_y // Config.GRID_SIZE)][int(new_x // Config.GRID_SIZE)] == 1):
                current_x = new_x
                if not path_pixels or distance(path_pixels[-1], (current_x, current_y)) >= 10:
                    path_pixels.append((current_x, current_y))
                logging.debug(f"Tekrar sola: ({current_x}, {current_y})")
                continue

        if dx > 0:
            step_x = min(step_size, dx)
            new_x = current_x + step_x
            new_y = current_y
            if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
                road_mask[int(new_y), int(new_x)] > 0 and 
                grid[int(new_y // Config.GRID_SIZE)][int(new_x // Config.GRID_SIZE)] == 1):
                current_x = new_x
                if not path_pixels or distance(path_pixels[-1], (current_x, current_y)) >= 10:
                    path_pixels.append((current_x, current_y))
                logging.debug(f"Sağa hareket: ({current_x}, {current_y})")
                continue

        if dy > 0:
            step_y = min(step_size, dy)
            new_y = current_y + step_y
            new_x = current_x
            if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
                road_mask[int(new_y), int(new_x)] > 0 and 
                grid[int(new_y // Config.GRID_SIZE)][int(new_x // Config.GRID_SIZE)] == 1):
                current_y = new_y
                if not path_pixels or distance(path_pixels[-1], (current_x, current_y)) >= 10:
                    path_pixels.append((current_x, current_y))
                logging.debug(f"Aşağı hareket: ({current_x}, {current_y})")
                continue

        logging.debug(f"Yol bulunamadı: Son nokta=({current_x}, {current_y}), Hedef=({goal_x}, {goal_y})")
        print(f"[UYARI] Yol bulunamadı: Son nokta=({current_x}, {current_y}), Hedef=({goal_x}, {goal_y})")
        break

    smoothed_path = smooth_path_with_bezier(path_pixels, num_points=20)
    logging.debug(f"Yumuşatılmış yol: {smoothed_path}")
    return smoothed_path

def print_grid_around_obstacle(grid, grid_x, grid_y, size=5):
    rows, cols = len(grid), len(grid[0])
    print("[GRID DURUMU] Engel etrafındaki hücreler:")
    for y in range(max(0, grid_y - size), min(rows, grid_y + size + 1)):
        row = ""
        for x in range(max(0, grid_x - size), min(cols, grid_x + size + 1)):
            row += f"{grid[y][x]} "
        print(f"Satır {y}: {row}")
    logging.debug(f"Grid durumu yazdırıldı: Merkez=({grid_x}, {grid_y})")

def find_road_center(grid_x, grid_y, road_mask, offset_left=5):
    cell_x = grid_x * Config.GRID_SIZE
    cell_y = grid_y * Config.GRID_SIZE
    best_x, best_y = cell_x + Config.GRID_SIZE // 2, cell_y + Config.GRID_SIZE // 2

    max_road_pixels = 0
    for y in range(cell_y, min(cell_y + Config.GRID_SIZE, Config.WINDOW_HEIGHT)):
        for x in range(cell_x, min(cell_x + Config.GRID_SIZE, Config.WINDOW_WIDTH)):
            if road_mask[y, x] > 0:
                road_pixels = np.sum(road_mask[y:y+3, x:x+3] > 0) if y+3 <= Config.WINDOW_HEIGHT and x+3 <= Config.WINDOW_WIDTH else 0
                if road_pixels > max_road_pixels:
                    max_road_pixels = road_pixels
                    best_x, best_y = x, y

    best_x = max(cell_x, best_x - offset_left)
    return best_x, best_y

def normalize_vector(x, z):
    magnitude = math.sqrt(x**2 + z**2)
    if magnitude == 0:
        return 0, 0
    return x / magnitude, z / magnitude

def calculate_forward_start(pixel_x, pixel_z, forward_x, forward_z, road_mask, grid):
    forward_x, forward_z = normalize_vector(forward_x, forward_z)
    logging.debug(f"Normalize edilmiş yön: forward_x={forward_x:.2f}, forward_z={forward_z:.2f}")

    max_offset = Config.FORWARD_OFFSET
    step = 5
    for offset in range(max_offset, 0, -step):
        angle = math.atan2(forward_z, forward_x)
        forward_x_offset = math.cos(angle) * offset
        forward_y_offset = -math.sin(angle) * offset
        new_x = pixel_x + forward_x_offset
        new_y = pixel_z + forward_y_offset

        grid_x, grid_y = int(new_x // Config.GRID_SIZE), int(new_y // Config.GRID_SIZE)
        if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
            road_mask[int(new_y), int(new_x)] > 0 and 
            0 <= grid_y < len(grid) and 0 <= grid_x < len(grid[0]) and 
            grid[grid_y][grid_x] == 1):
            logging.debug(f"Önde başlangıç noktası bulundu: offset={offset}, nokta=({new_x:.2f}, {new_y:.2f})")
            return (new_x, new_y)
    
    angle = math.atan2(forward_z, forward_x)
    new_x = pixel_x + math.cos(angle) * Config.MIN_FORWARD_STEP
    new_y = pixel_z - math.sin(angle) * Config.MIN_FORWARD_STEP
    grid_x, grid_y = int(new_x // Config.GRID_SIZE), int(new_y // Config.GRID_SIZE)
    if (0 <= new_y < Config.WINDOW_HEIGHT and 0 <= new_x < Config.WINDOW_WIDTH and 
        road_mask[int(new_y), int(new_x)] > 0 and 
        0 <= grid_y < len(grid) and 0 <= grid_x < len(grid[0]) and 
        grid[grid_y][grid_x] == 1):
        logging.debug(f"Minimum ileriye adım atıldı: nokta=({new_x:.2f}, {new_y:.2f})")
        return (new_x, new_y)
    
    logging.debug(f"Önde uygun nokta bulunamadı, mevcut konum kullanılıyor: ({pixel_x}, {pixel_z})")
    return (pixel_x, pixel_z)

def setup_socket():
    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.settimeout(5.0)
    try:
        server.bind((Config.HOST, Config.PORT))
        server.listen(1)
        server.setblocking(False)
        logging.info(f"Dinleniyor: {Config.HOST}:{Config.PORT}")
        print(f"[BİLGİ] Dinleniyor: {Config.HOST}:{Config.PORT}")
        return server
    except Exception as e:
        logging.error(f"Soket başlatma hatası: {e}")
        print(f"[-] Soket başlatma hatası: {e}")
        return None

def process_map_image(image_path):
    img = cv2.imread(image_path)
    if img is None:
        logging.error("Harita görüntüsü yüklenemedi!")
        print("[-] Harita görüntüsü yüklenemedi!")
        return None, [], [], None

    img = cv2.resize(img, (Config.WINDOW_WIDTH, Config.WINDOW_HEIGHT))
    gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
    road_threshold = 50
    _, road_mask = cv2.threshold(gray, road_threshold, 255, cv2.THRESH_BINARY_INV)
    _, obstacle_mask = cv2.threshold(gray, road_threshold, 255, cv2.THRESH_BINARY)

    cv2.imwrite("roads.jpg", road_mask)
    cv2.imwrite("obstacles.jpg", obstacle_mask)
    logging.info("Maskeler kaydedildi: roads.jpg, obstacles.jpg")
    print("[BİLGİ] Maskeler kaydedildi: roads.jpg, obstacles.jpg")

    grid = [[0] * (Config.WINDOW_WIDTH // Config.GRID_SIZE) for _ in range(Config.WINDOW_HEIGHT // Config.GRID_SIZE)]
    for y in range(0, Config.WINDOW_HEIGHT, Config.GRID_SIZE):
        for x in range(0, Config.WINDOW_WIDTH, Config.GRID_SIZE):
            if road_mask[y, x] > 0:
                grid[y // Config.GRID_SIZE][x // Config.GRID_SIZE] = 1

    road_cells = sum(row.count(1) for row in grid)
    logging.debug(f"Grid boyutu: {len(grid)}x{len(grid[0])}, Yol hücreleri: {road_cells}")
    print(f"[BİLGİ] Grid boyutu: {len(grid)}x{len(grid[0])}, Yol hücreleri: {road_cells}")

    path = []
    path_pixels = []
    gray_rgb = cv2.cvtColor(gray, cv2.COLOR_GRAY2RGB)
    img_surface = pygame.surfarray.make_surface(np.transpose(gray_rgb, (1, 0, 2)))

    road_pixels = np.sum(road_mask > 0)
    obstacle_pixels = np.sum(obstacle_mask > 0)
    logging.debug(f"Yol pikselleri: {road_pixels}, Engel pikselleri: {obstacle_pixels}")
    print(f"[BİLGİ] Yol pikselleri: {road_pixels}, Engel pikselleri: {obstacle_pixels}")

    return img_surface, path_pixels, grid, road_mask

def map_coordinates(unity_x, unity_z):
    norm_x = (unity_x - Config.UNITY_X_MIN) / (Config.UNITY_X_MAX - Config.UNITY_X_MIN)
    norm_z = (unity_z - Config.UNITY_Z_MIN) / (Config.UNITY_Z_MAX - Config.UNITY_Z_MIN)
    norm_x = max(0, min(1, norm_x))
    norm_z = max(0, min(1, norm_z))
    pixel_x = int(norm_x * Config.WINDOW_WIDTH)
    pixel_z = int((1 - norm_z) * Config.WINDOW_HEIGHT)
    return pixel_x, pixel_z

def send_path_to_unity(conn, backward_pixels, path_pixels, stop=False):
    if conn is None:
        logging.warning("Bağlantı yok, sinyal gönderilemedi!")
        print("[-] Bağlantı yok, sinyal gönderilemedi!")
        return False
    try:
        if stop:
            message = "STOP\n"
        else:
            backward_str = ";".join(f"{x:.2f},{y:.2f}" for x, y in backward_pixels)
            path_str = ";".join(f"{x:.2f},{y:.2f}" for x, y in path_pixels)
            message = f"BACKWARD_PATH:{backward_str};PATH:{path_str}\n"
        conn.send(message.encode('utf-8'))
        logging.debug(f"Gönderildi: {message.strip()}")
        print(f"[BİLGİ] Gönderildi: {message.strip()}")
        return True
    except Exception as e:
        logging.error(f"Sinyal gönderme hatası: {e}")
        print(f"[-] Sinyal gönderme hatası: {e}")
        return False

def mark_obstacle(grid, pixel_x, pixel_z, forward_x, forward_z, obstacle_type):
    angle = math.atan2(forward_z, forward_x)
    offset_distance = 10
    obs_x = pixel_x + math.cos(angle) * offset_distance
    obs_y = pixel_z - math.sin(angle) * offset_distance
    obs_y_shifted = obs_y - 20
    grid_x, grid_y = int(obs_x // Config.GRID_SIZE), int(obs_y // Config.GRID_SIZE)

    if 0 <= grid_y < len(grid) and 0 <= grid_x < len(grid[0]):
        dist = math.sqrt((obs_x - pixel_x)**2 + (obs_y - pixel_z)**2)
        logging.debug(f"Engel mesafesi: {dist:.2f} birim, Tür: {obstacle_type}, Konum: ({grid_x}, {grid_y})")
        print(f"[BİLGİ] Engel mesafesi: {dist:.2f} birim, Tür: {obstacle_type}, Konum: ({grid_x}, {grid_y})")

        if obstacle_type == "AvoidFromDistance":
            for dy in range(-Config.AVOIDANCE_RADIUS, Config.AVOIDANCE_RADIUS + 1):
                for dx in range(-Config.AVOIDANCE_RADIUS, Config.AVOIDANCE_RADIUS + 1):
                    nx, ny = grid_x + dx, grid_y + dy
                    if 0 <= ny < len(grid) and 0 <= nx < len(grid[0]):
                        grid[ny][nx] = 0
            logging.debug(f"Grid alanı kapatıldı: Merkez=({grid_x}, {grid_y}), Yarıçap={Config.AVOIDANCE_RADIUS}")
            print(f"[BİLGİ] Grid alanı kapatıldı: Merkez=({grid_x}, {grid_y}), Yarıçap={Config.AVOIDANCE_RADIUS}")
        elif obstacle_type == "BlockPath":
            for dy in range(-Config.BLOCK_PATH_WIDTH, Config.BLOCK_PATH_WIDTH + 1):
                for dx in range(-Config.BLOCK_PATH_WIDTH, Config.BLOCK_PATH_WIDTH + 1):
                    nx, ny = grid_x + dx, grid_y + dy
                    if 0 <= ny < len(grid) and 0 <= nx < len(grid[0]):
                        grid[ny][nx] = 0
            logging.debug(f"Yol kapatıldı: Merkez=({grid_x}, {grid_y}), Genişlik={Config.BLOCK_PATH_WIDTH}")
            print(f"[BİLGİ] Yol kapatıldı: Merkez=({grid_x}, {grid_y}), Genişlik={Config.BLOCK_PATH_WIDTH}")
        elif obstacle_type == "StopObstacle":
            logging.debug(f"StopObstacle tespit edildi: ({grid_x}, {grid_y})")
            print(f"[BİLGİ] StopObstacle tespit edildi: ({grid_x}, {grid_y})")
            return dist, True
        else:
            grid[grid_y][grid_x] = 0
            logging.debug(f"Grid[{grid_y}][{grid_x}] kapatıldı")
            print(f"[BİLGİ] Grid[{grid_y}][{grid_x}] kapatıldı")

        print_grid_around_obstacle(grid, grid_x, grid_y)
        obstacle_pixels.append((obs_x, obs_y_shifted))
        logging.debug(f"Engel işaretlendi: ({obs_x:.2f}, {obs_y_shifted:.2f}), Tür: {obstacle_type}")
        print(f"[BİLGİ] Engel işaretlendi: ({obs_x:.2f}, {obs_y_shifted:.2f}), Tür: {obstacle_type}")
        return dist, False
    
    logging.debug(f"Engel grid dışında: ({grid_x}, {grid_y})")
    print(f"[UYARI] Engel grid dışında: ({grid_x}, {grid_y})")
    return 0, False

def draw_obstacle_indicator(screen, dist, forward_x, forward_z, font):
    if dist == 0:
        return

    angle = math.atan2(forward_z, forward_x) * 180 / math.pi
    if -45 <= angle <= 45:
        direction = "Ön"
        arrow_points = [(0, -10), (10, 10), (-10, 10)]
    elif 45 < angle <= 135:
        direction = "Sağ"
        arrow_points = [(10, 0), (-10, 10), (-10, -10)]
    elif -135 <= angle < -45:
        direction = "Sol"
        arrow_points = [(-10, 0), (10, 10), (10, -10)]
    else:
        direction = "Arka"
        arrow_points = [(0, 10), (10, -10), (-10, -10)]

    if dist < 15:
        warning = "Tehlikeli!"
        bar_color = (220, 20, 60)
        bg_color = (50, 10, 15, 200)
    elif dist < 30:
        warning = "Dikkat!"
        bar_color = (255, 140, 0)
        bg_color = (60, 30, 0, 200)
    else:
        warning = "Güvenli"
        bar_color = (50, 205, 50)
        bg_color = (10, 50, 10, 200)

    panel_width, panel_height = 250, 60
    panel_x, panel_y = 10, 10
    corner_radius = 10

    panel_surface = Surface((panel_width, panel_height), pygame.SRCALPHA)
    pygame.draw.rect(panel_surface, bg_color, (0, 0, panel_width, panel_height), border_radius=corner_radius)
    pygame.draw.rect(panel_surface, (200, 200, 200, 150), (0, 0, panel_width, panel_height), 2, border_radius=corner_radius)

    bar_width, bar_height = 180, 8
    bar_x, bar_y = 60, panel_height - 20
    max_distance = 50
    fill_width = bar_width * min(dist, max_distance) / max_distance

    pygame.draw.rect(panel_surface, (100, 100, 100, 150), (bar_x, bar_y, bar_width, bar_height), border_radius=4)
    pygame.draw.rect(panel_surface, bar_color, (bar_x, bar_y, fill_width, bar_height), border_radius=4)

    arrow_surface = Surface((20, 20), pygame.SRCALPHA)
    translated_points = [(x + 10, y + 10) for x, y in arrow_points]
    filled_polygon(arrow_surface, translated_points, bar_color)
    panel_surface.blit(arrow_surface, (10, 10))

    text = f"{direction}: {dist:.1f}m - {warning}"
    text_surface = font.render(text, True, (255, 255, 255))
    shadow_surface = font.render(text, True, (0, 0, 0, 150))
    panel_surface.blit(shadow_surface, (60, 10))
    panel_surface.blit(text_surface, (58, 8))

    screen.blit(panel_surface, (panel_x, panel_y))

def draw_line(screen, start, end, color=(255, 255, 0), thickness=7):
    pygame.draw.line(screen, color, start, end, thickness)

def distance(p1, p2):
    return math.sqrt((p1[0] - p2[0])**2 + (p1[1] - p2[1])**2)

pygame.init()
screen = pygame.display.set_mode((Config.WINDOW_WIDTH, Config.WINDOW_HEIGHT))
pygame.display.set_caption("Araç Yol Planlama")
clock = pygame.time.Clock()
font = pygame.font.SysFont("Arial", 24, bold=True)
notification_font = pygame.font.SysFont("Arial", 16, bold=True)
notification_manager = NotificationManager(notification_font, Config.WINDOW_WIDTH, max_notifications=3)

background, path_pixels, grid, road_mask = process_map_image("map.jpg")
if background is None:
    logging.error("Siyah arka plan kullanılıyor.")
    print("[-] Siyah arka plan kullanılıyor.")
    background = pygame.Surface((Config.WINDOW_WIDTH, Config.WINDOW_HEIGHT))
    background.fill((0, 0, 0))
    path_pixels = []
    grid = [[0] * (Config.WINDOW_WIDTH // Config.GRID_SIZE) for _ in range(Config.WINDOW_HEIGHT // Config.GRID_SIZE)]
    road_mask = np.zeros((Config.WINDOW_HEIGHT, Config.WINDOW_WIDTH), dtype=np.uint8)

server = setup_socket()
conn = None
addr = None
last_reconnect_attempt = 0

unity_x, unity_y, unity_z = 0, 0, 0
forward_x, forward_z = 0, 0
last_pixel_x, last_pixel_z = 0, 0
running = True
goal_pos = None
goal_pixel = None
path = []
path_pixels = []
last_path_time = 0
force_repath = False
obstacle_pixels = []
obstacle_dist = 0
last_obstacle_time = 0
thinking = False
thinking_start_time = 0
stop_vehicle = False
stop_start_time = 0
at_goal = False
normal_mode = True

while running:
    clock.tick(60)
    for event in pygame.event.get():
        if event.type == pygame.QUIT:
            running = False
        elif event.type == pygame.MOUSEBUTTONDOWN and event.button == 1 and normal_mode:
            x, y = pygame.mouse.get_pos()
            grid_x, grid_y = x // Config.GRID_SIZE, y // Config.GRID_SIZE
            if (0 <= grid_y < len(grid) and 0 <= grid_x < len(grid[0]) and 
                grid[grid_y][grid_x] == 1 and road_mask[y, x] > 0):
                start_pixel = (pixel_x, pixel_z)
                goal_pixel = (x, y)
                goal_pos = (grid_x, grid_y)
                path_pixels = straight_path_with_left_up(start_pixel, goal_pixel, grid, road_mask, step_size=12)
                force_repath = False
                thinking = False
                stop_vehicle = False
                at_goal = False
                obstacle_dist = 0
                last_obstacle_time = 0
                notification_manager.add_message("Hedef Belirlendi!", priority=1, duration=4.0, fade_time=0.4)
                logging.debug(f"Yeni hedef: {goal_pos}, Piksel: ({x}, {y})")
                print(f"[BİLGİ] Yeni hedef: {goal_pos}, Piksel: ({x}, {y})")
            else:
                notification_manager.add_message("Hata: Geçersiz Hedef!", priority=2, duration=4.0, fade_time=0.4)
                logging.debug(f"Tıklanan nokta yol üzerinde değil: Grid=({grid_x}, {grid_y})")
                print(f"[UYARI] Tıklanan nokta yol üzerinde değil: Grid=({grid_x}, {grid_y})")
        elif event.type == pygame.KEYDOWN and event.key == pygame.K_o:
            decoded = "OBSTACLE:AvoidFromDistance"

    if conn is None and time.time() - last_reconnect_attempt > Config.RECONNECT_INTERVAL:
        if server is None:
            server = setup_socket()
            if server is None:
                continue
        try:
            conn, addr = server.accept()
            conn.setblocking(False)
            conn.settimeout(2.0)
            logging.info(f"Bağlandı: {addr}")
            print(f"[BİLGİ] Bağlandı: {addr}")
        except socket.timeout:
            logging.debug("Bağlantı bekleniyor, zaman aşımı")
        except Exception as e:
            logging.error(f"Bağlantı hatası: {e}")
            print(f"[-] Bağlantı hatası: {e}")
            last_reconnect_attempt = time.time()

    if conn is not None:
        try:
            data = conn.recv(1024)
            if not data:
                logging.warning("Client bağlantısı koptu")
                print("[-] Client bağlantısı koptu")
                conn.close()
                conn = None
                addr = None
                continue
            try:
                messages = data.decode('utf-8').splitlines()
                for decoded in messages:
                    decoded = decoded.strip()
                    if not decoded:
                        continue
                    logging.debug(f"Alınan veri: '{decoded}'")
                    print(f"[BİLGİ] Alınan veri: '{decoded}'")
                    if decoded.startswith("OBSTACLE:"):
                        _, obstacle_type = decoded.split(":", 1)
                        logging.info(f"Engel sinyali alındı: {obstacle_type}")
                        print(f"[BİLGİ] Engel sinyali alındı: {obstacle_type}")
                        pixel_x, pixel_z = map_coordinates(unity_x, unity_z)
                        dist, should_stop = mark_obstacle(grid, pixel_x, pixel_z, forward_x, forward_z, obstacle_type)
                        if dist > 0:
                            obstacle_dist = dist
                            last_obstacle_time = time.time()
                            thinking = True
                            thinking_start_time = time.time()
                            stop_vehicle = should_stop
                            if should_stop:
                                stop_start_time = time.time()
                                notification_manager.add_message("Engel Tespit Edildi: Araç Duruyor!", priority=3, duration=5.0, fade_time=0.5)
                                send_path_to_unity(conn, [], [], stop=True)
                            else:
                                notification_manager.add_message("Engel Tespit Edildi: Sola Dönüş Rotası Hesaplanıyor!", priority=3, duration=5.0, fade_time=0.5)
                                start_pixel = calculate_forward_start(pixel_x, pixel_z, forward_x, forward_z, road_mask, grid)
                                logging.debug(f"Engel sonrası başlangıç noktası: ({start_pixel[0]:.2f}, {start_pixel[1]:.2f})")
                                if goal_pixel is not None:
                                    grid_copy = copy.deepcopy(grid)
                                    path_pixels = straight_path_with_left_up(
                                        start_pixel, goal_pixel, grid_copy, road_mask, 
                                        step_size=12, forward_x=forward_x, forward_z=forward_z, 
                                        is_obstacle_avoidance=True
                                    )
                                    if path_pixels:
                                        if send_path_to_unity(conn, [], path_pixels):
                                            notification_manager.add_message("Sola Dönüş Rotası Oluşturuldu!", priority=2, duration=4.0, fade_time=0.4)
                                            print(f"[BİLGİ] Sola dönüş rotası başarıyla gönderildi! Uzunluk: {len(path_pixels)}")
                                        else:
                                            notification_manager.add_message("Hata: Rota Gönderilemedi!", priority=3, duration=4.0, fade_time=0.4)
                                            print(f"[-] Yeni rota gönderilemedi!")
                                            conn = None
                                            addr = None
                                    else:
                                        notification_manager.add_message("Hata: Sola Dönüş Rotası Bulunamadı!", priority=3, duration=4.0, fade_time=0.4)
                                        logging.warning("Sola dönüş rotası hesaplanamadı!")
                                        print("[-] Sola dönüş rotası hesaplanamadı!")
                                else:
                                    notification_manager.add_message("Orijinal Hedef Yok!", priority=2, duration=4.0, fade_time=0.4)
                                    print("[UYARI] Orijinal hedef yok!")
                                thinking = False
                                force_repath = False
                            obstacle_dist = 0
                    elif decoded == "REQUEST_PATH":
                        logging.info("Yeni rota talebi alındı!")
                        print("[BİLGİ] Yeni rota talebi alındı!")
                        force_repath = True
                    elif decoded.startswith("POS:"):
                        try:
                            _, coords = decoded.split(":", 1)
                            coords_list = coords.split(',')
                            if len(coords_list) != 5:
                                raise ValueError(f"Expected 5 values, got {len(coords_list)}")
                            unity_x, unity_y, unity_z, forward_x, forward_z = map(float, coords_list)
                            pixel_x, pixel_z = map_coordinates(unity_x, unity_z)
                            pixel_x = max(0, min(Config.WINDOW_WIDTH - 1, pixel_x))
                            pixel_z = max(0, min(Config.WINDOW_HEIGHT - 1, pixel_z))
                            logging.debug(f"Konum alındı: X={unity_x:.2f}, Y={unity_y:.2f}, Z={unity_z:.2f}, Yön: ({forward_x:.2f}, {forward_z:.2f}), Piksel: ({pixel_x:.2f}, {pixel_z:.2f})")
                            print(f"[BİLGİ] Konum alındı: X={unity_x:.2f}, Y={unity_y:.2f}, Z={unity_z:.2f}, Piksel: ({pixel_x:.2f}, {pixel_z:.2f})")
                        except ValueError as e:
                            logging.warning(f"Geçersiz konum verisi: {decoded}, Hata: {e}")
                            print(f"[-] Geçersiz konum verisi: {decoded}, Hata: {e}")
                    else:
                        logging.warning(f"Geçersiz veri: {decoded}")
                        print(f"[-] Geçersiz veri: {decoded}")
            except UnicodeDecodeError:
                logging.error("Kodlama hatası: Geçersiz veri alındı")
                print("[-] Kodlama hatası: Geçersiz veri alındı")
        except BlockingIOError:
            pass
        except Exception as e:
            logging.error(f"Hata: {e}")
            print(f"[-] Hata: {e}")
            conn.close()
            conn = None
            addr = None

    pixel_x, pixel_z = map_coordinates(unity_x, unity_z)
    pixel_x = max(0, min(Config.WINDOW_WIDTH - 1, pixel_x))
    pixel_z = max(0, min(Config.WINDOW_HEIGHT - 1, pixel_z))
    current_time = time.time()

    if obstacle_dist > 0 and (current_time - last_obstacle_time > Config.OBSTACLE_DISPLAY_TIMEOUT):
        obstacle_dist = 0
        notification_manager.add_message("Yeni Rota Yapılandırılıyor!", priority=2, duration=3.0, fade_time=0.4)
        logging.debug("Engel göstergesi zaman aşımına uğradı, sıfırlandı.")
        print("[BİLGİ] Engel göstergesi zaman aşımına uğradı, sıfırlandı.")

    if goal_pos is not None and force_repath and not thinking and not stop_vehicle and normal_mode:
        logging.debug(f"Rota yenileme tetiklendi! force_repath={force_repath}")
        print(f"[BİLGİ] Rota yenileme tetiklendi! force_repath={force_repath}")
        start_pixel = (pixel_x, pixel_z)
        grid_copy = copy.deepcopy(grid)
        path_pixels = []

        grid_start_x, grid_start_y = start_pixel[0] // Config.GRID_SIZE, start_pixel[1] // Config.GRID_SIZE
        if 0 <= grid_start_y < len(grid_copy) and 0 <= grid_start_x < len(grid_copy[0]) and grid_copy[grid_start_y][grid_start_x] == 1:
            notification_manager.add_message("Rota Planlanıyor...", priority=2, duration=3.0, fade_time=0.4)
            path_pixels = straight_path_with_left_up(start_pixel, goal_pixel, grid_copy, road_mask, step_size=12)
            last_path_time = current_time
            force_repath = False
            logging.debug(f"Yeni rota: Başlangıç=({start_pixel[0]}, {start_pixel[1]}), Hedef=({goal_pixel[0]}, {goal_pixel[1]}), Uzunluk={len(path_pixels)}")
            print(f"[BİLGİ] Yeni rota: Başlangıç=({start_pixel[0]}, {start_pixel[1]}), Hedef=({goal_pixel[0]}, {goal_pixel[1]}), Uzunluk={len(path_pixels)}")

            if path_pixels:
                if send_path_to_unity(conn, [], path_pixels):
                    notification_manager.add_message("Rota Oluşturuldu!", priority=2, duration=4.0, fade_time=0.4)
                    print(f"[BİLGİ] Yeni rota başarıyla gönderildi! Uzunluk: {len(path_pixels)}")
                else:
                    notification_manager.add_message("Hata: Rota Gönderilemedi!", priority=3, duration=4.0, fade_time=0.4)
                    print(f"[-] Yeni rota gönderilemedi!")
                    conn = None
                    addr = None
            else:
                notification_manager.add_message("Hata: Rota Bulunamadı!", priority=3, duration=4.0, fade_time=0.4)
                logging.warning("Rota hesaplanamadı!")
                print("[-] Rota hesaplanamadı!")
        else:
            min_dist = float('inf')
            nearest_start = start_pixel
            search_range = 30
            for y in range(max(0, grid_start_y - search_range), min(len(grid_copy), grid_start_y + search_range)):
                for x in range(max(0, grid_start_x - search_range), min(len(grid_copy[0]), grid_start_x + search_range)):
                    if grid_copy[y][x] == 1:
                        dist = abs(x - grid_start_x) + abs(y - grid_start_y)
                        if dist < min_dist:
                            min_dist = dist
                            nearest_start = (x * Config.GRID_SIZE + Config.GRID_SIZE // 2, y * Config.GRID_SIZE + Config.GRID_SIZE // 2)
            if nearest_start != start_pixel:
                path_pixels = straight_path_with_left_up(nearest_start, goal_pixel, grid_copy, road_mask, step_size=12)
                last_path_time = current_time
                force_repath = False
                logging.debug(f"En yakın başlangıç: {nearest_start}, Hedef={goal_pixel}, Uzunluk={len(path_pixels)}")
                print(f"[BİLGİ] En yakın başlangıç: {nearest_start}, Hedef={goal_pixel}, Uzunluk={len(path_pixels)}")
                if path_pixels:
                    if send_path_to_unity(conn, [], path_pixels):
                        notification_manager.add_message("Alternatif Rota Oluşturuldu!", priority=2, duration=4.0, fade_time=0.4)
                        print(f"[BİLGİ] Alternatif rota başarıyla gönderildi!")
                    else:
                        notification_manager.add_message("Hata: Alternatif Rota Gönderilemedi!", priority=3, duration=4.0, fade_time=0.4)
                        print(f"[-] Alternatif rota gönderilemedi!")
                        conn = None
                        addr = None
                else:
                    notification_manager.add_message("Hata: Alternatif Rota Oluşturulamadı!", priority=3, duration=4.0, fade_time=0.4)
                    logging.warning("Alternatif başlangıçla rota bulunamadı!")
                    print("[-] Alternatif başlangıçla rota bulunamadı!")
            else:
                notification_manager.add_message("Hata: Başlangıç Noktası Geçersiz!", priority=3, duration=4.0, fade_time=0.4)
                logging.warning(f"Başlangıç için yol hücresi bulunamadı! Piksel=({pixel_x}, {pixel_z})")
                print(f"[-] Başlangıç için yol hücresi bulunamadı! Piksel=({pixel_x}, {pixel_z})")

    if goal_pos is not None and not at_goal:
        grid_x, grid_y = pixel_x // Config.GRID_SIZE, pixel_z // Config.GRID_SIZE
        if (grid_x, grid_y) == goal_pos:
            at_goal = True
            obstacle_dist = 0
            last_obstacle_time = 0
            notification_manager.add_message("Hedefe Ulaşıldı! 🎉", priority=3, duration=6.0, fade_time=0.6)

    if stop_vehicle and (current_time - stop_start_time >= Config.STOP_TIMEOUT):
        stop_vehicle = False
        force_repath = True
        obstacle_dist = 0
        last_obstacle_time = 0
        notification_manager.add_message("Zaman Aşımı: Yeni Rota Planlanıyor...", priority=2, duration=3.0, fade_time=0.4)
        logging.info("StopObstacle zaman aşımı, yeni rota hesaplanıyor!")
        print(f"[BİLGİ] StopObstacle zaman aşımı, yeni rota hesaplanıyor!")

    if stop_vehicle:
        send_path_to_unity(conn, [], [], stop=True)

    if thinking and (current_time - thinking_start_time >= Config.THINKING_TIME + Config.PAUSE_ON_OBSTACLE):
        thinking = False
        force_repath = True
        notification_manager.add_message("Yeni Rota Planlanıyor...", priority=2, duration=3.0, fade_time=0.4)

    screen.blit(background, (0, 0))
    for obs_x, obs_y in obstacle_pixels:
        pygame.draw.rect(screen, (255, 0, 0), (obs_x, obs_y, Config.GRID_SIZE, Config.GRID_SIZE))
    
    if normal_mode:
        for i in range(len(path_pixels) - 1):
            draw_line(screen, path_pixels[i], path_pixels[i + 1], color=(255, 255, 0), thickness=7)

    if goal_pixel is not None:
        pygame.draw.circle(screen, (0, 255, 0), goal_pixel, 5)
    if 0 <= pixel_x < Config.WINDOW_WIDTH and 0 <= pixel_z < Config.WINDOW_HEIGHT:
        pygame.draw.circle(screen, (255, 0, 0), (int(pixel_x), int(pixel_z)), 10)
        logging.debug(f"Konum çizildi: Piksel=({pixel_x:.2f}, {pixel_z:.2f})")
        print(f"[BİLGİ] Konum çizildi: Piksel=({pixel_x:.2f}, {pixel_z:.2f})")
    else:
        logging.warning(f"Konum ekran dışında: Piksel=({pixel_x:.2f}, {pixel_z:.2f})")
        print(f"[UYARI] Konum ekran dışında: Piksel=({pixel_x:.2f}, {pixel_z:.2f})")

    status = "Duruyor" if stop_vehicle else "Hareket Ediyor"
    text_surface = font.render(f"Konum: X={unity_x:.2f}, Z={unity_z:.2f} | Durum: {status}", True, (255, 255, 255))
    screen.blit(text_surface, (10, Config.WINDOW_HEIGHT - 60))

    if obstacle_dist > 0 and (current_time - last_obstacle_time <= Config.OBSTACLE_DISPLAY_TIMEOUT):
        draw_obstacle_indicator(screen, obstacle_dist, forward_x, forward_z, font)

    notification_manager.draw(screen, current_time)
    pygame.display.flip()
    last_pixel_x, last_pixel_z = pixel_x, pixel_z

pygame.quit()
if conn is not None:
    conn.close()
server.close()
logging.info("Uygulama kapatıldı")
print("[BİLGİ] Uygulama kapatıldı")