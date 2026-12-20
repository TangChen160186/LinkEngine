import ctypes, ctypes.wintypes as wt, subprocess, time, os, sys
from PIL import ImageGrab

u = ctypes.windll.user32
try: u.SetProcessDPIAware()
except Exception: pass

ROOT = r"E:\LinkEngine"
OUT = os.path.join(ROOT, ".workbuddy-ai", "playtest")
EXE = os.path.join(ROOT, r"src\LinkEngine.Player\bin\Debug\net11.0\LinkEngine.Player.exe")
PROJECT = os.path.join(ROOT, "samples", "StarterProject")

EnumProc = ctypes.WINFUNCTYPE(ctypes.c_bool, wt.HWND, wt.LPARAM)
def find_window(substr):
    found = []
    def cb(hwnd, lparam):
        if not u.IsWindowVisible(hwnd): return True
        buf = ctypes.create_unicode_buffer(512)
        u.GetWindowTextW(hwnd, buf, 512)
        if substr.lower() in buf.value.lower():
            found.append((hwnd, buf.value))
        return True
    u.EnumWindows(EnumProc(cb), 0)
    return found[0] if found else (None, None)

def client_rect(hwnd):
    rc = wt.RECT(); u.GetClientRect(hwnd, ctypes.byref(rc))
    pt = wt.POINT(0, 0); u.ClientToScreen(hwnd, ctypes.byref(pt))
    return pt.x, pt.y, rc.right - rc.left, rc.bottom - rc.top

def shot(hwnd, name):
    x, y, w, h = client_rect(hwnd)
    img = ImageGrab.grab(bbox=(x, y, x + w, y + h))
    path = os.path.join(OUT, name)
    img.save(path)
    print("SHOT", name, img.size, flush=True)

def mouse_move_rel(dx, dy, steps=25):
    for i in range(steps):
        ctypes.windll.user32.mouse_event(0x0001, int(dx / steps), int(dy / steps), 0, 0)
        time.sleep(0.008)

def mouse_button(down):
    u.mouse_event(0x0002 if down else 0x0004, 0, 0, 0, 0)

def key(vk, down):
    u.keybd_event(vk, 0, 0 if down else 0x0002, 0)

def tap(vk, hold=0.05):
    key(vk, True); time.sleep(hold); key(vk, False)

# FPSRange interactive playtest: click to capture, fire, look, move, reload, Esc release, Esc quit.
log_path = os.path.join(OUT, "player_playtest_stdout.txt")
logf = open(log_path, "w", encoding="utf-8")
proc = subprocess.Popen([EXE, "--project", PROJECT, "--scene", "FPSRange", "--width", "1280", "--height", "720", "--no-vsync", "--stats"],
                        stdout=logf, stderr=subprocess.STDOUT)
hwnd = None
for _ in range(80):
    time.sleep(0.15)
    hwnd, title = find_window("LinkEngine Player")
    if hwnd: break
if not hwnd:
    print("ERROR: player window not found"); proc.terminate(); sys.exit(1)
print("HWND", hwnd, "title", title, "rect", client_rect(hwnd), flush=True)
u.ShowWindow(hwnd, 9)
u.SetForegroundWindow(hwnd)
time.sleep(1.4)
x, y, w, h = client_rect(hwnd)
cx, cy = x + w // 2, y + h // 2
shot(hwnd, "play_01_idle.png")

# Focus + click to lock cursor (first click is consumed by the focus/capture transition).
u.SetCursorPos(cx, cy); time.sleep(0.1)
mouse_button(True); time.sleep(0.06); mouse_button(False)
time.sleep(0.6)
shot(hwnd, "play_02_captured.png")

# Fire a controlled two-round burst at the centre target: LMB down ~0.28s.
mouse_button(True); time.sleep(0.26); mouse_button(False)
time.sleep(0.18)
shot(hwnd, "play_03_after_burst.png")

# Wait for auto reload, capture HUD state.
time.sleep(0.95)
shot(hwnd, "play_04_after_reload.png")

# Mouse look: drag right/up, then fire again at what is now in front.
mouse_move_rel(240, -70)
time.sleep(0.3)
shot(hwnd, "play_05_after_look.png")

# Walk forward + sprint for a moment while looking around.
key(0x57, True)  # W
key(0x10, True)  # Shift
time.sleep(1.0)
key(0x10, False); key(0x57, False)
time.sleep(0.25)
shot(hwnd, "play_06_after_move.png")

# Fire another burst & manually reload.
mouse_button(True); time.sleep(0.16); mouse_button(False)
time.sleep(0.12)
tap(0x52)  # R
time.sleep(0.12)
shot(hwnd, "play_07_reloading.png")
time.sleep(0.95)

# Esc releases cursor, second Esc exits.
tap(0x1B)
time.sleep(0.5)
shot(hwnd, "play_08_released.png")
tap(0x1B)
for _ in range(30):
    if proc.poll() is not None: break
    time.sleep(0.1)
if proc.poll() is None:
    print("WARN: process did not exit on second Esc; terminating")
    proc.terminate()
else:
    print("EXIT_CODE", proc.returncode)
logf.close()
print("--- stdout ---")
print(open(log_path, encoding="utf-8").read())
