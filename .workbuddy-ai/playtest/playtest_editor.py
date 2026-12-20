import ctypes, ctypes.wintypes as wt, subprocess, time, os, sys
from PIL import ImageGrab

u = ctypes.windll.user32
try: u.SetProcessDPIAware()
except Exception: pass

ROOT = r"E:\LinkEngine"
OUT = os.path.join(ROOT, ".workbuddy-ai", "playtest")
EXE = os.path.join(ROOT, r"src\LinkEngine.Editor\bin\Debug\net11.0-windows\LinkEngine.Editor.exe")
PROJECT = os.path.join(ROOT, "samples", "StarterProject")

EnumProc = ctypes.WINFUNCTYPE(ctypes.c_bool, wt.HWND, wt.LPARAM)
def find_window(substr):
    found = []
    def cb(hwnd, lparam):
        if not u.IsWindowVisible(hwnd): return True
        buf = ctypes.create_unicode_buffer(512)
        u.GetWindowTextW(hwnd, buf, 512)
        if substr.lower() in buf.value.lower(): found.append((hwnd, buf.value))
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
    path = os.path.join(OUT, name); img.save(path)
    print("SHOT", name, img.size, flush=True)
    return img

def mouse_button(down): u.mouse_event(0x0002 if down else 0x0004, 0, 0, 0, 0)
def key(vk, down): u.keybd_event(vk, 0, 0 if down else 0x0002, 0)
def tap(vk, hold=0.05): key(vk, True); time.sleep(hold); key(vk, False)
def move_rel(dx, dy, steps=20):
    for _ in range(steps):
        u.mouse_event(0x0001, int(dx / steps), int(dy / steps), 0, 0); time.sleep(0.01)

log_path = os.path.join(OUT, "editor_playtest_stdout.txt")
logf = open(log_path, "w", encoding="utf-8")
proc = subprocess.Popen([EXE, "--project", PROJECT, "--scene", "Assets/Scenes/FPSRange.lescene", "--play"],
                        stdout=logf, stderr=subprocess.STDOUT)
hwnd = None
for _ in range(100):
    time.sleep(0.15)
    hwnd, title = find_window("LinkEngine — FPSRange")
    if hwnd: break
if not hwnd:
    print("ERROR: editor window not found"); proc.terminate(); sys.exit(1)
print("HWND", hwnd, "title", title, "client", client_rect(hwnd), flush=True)
u.ShowWindow(hwnd, 9); u.SetForegroundWindow(hwnd)
time.sleep(2.0)
x, y, w, h = client_rect(hwnd)
# Game view sits in the centre top dock; click slightly left of its centre to stay clear of the stats pill.
gx, gy = x + int(w * 0.45), y + int(h * 0.40)
print("click game view at", gx, gy, "window", (x, y, w, h), flush=True)
shot(hwnd, "ed_01_play_idle.png")

u.SetCursorPos(gx, gy); time.sleep(0.1)
mouse_button(True); time.sleep(0.06); mouse_button(False)
time.sleep(0.7)
shot(hwnd, "ed_02_captured.png")

# Fire a short burst at the centre target.
mouse_button(True); time.sleep(0.22); mouse_button(False)
time.sleep(0.25)
shot(hwnd, "ed_03_after_burst.png")

# Look right and up a little, then screenshot.
move_rel(160, -45)
time.sleep(0.3)
shot(hwnd, "ed_04_after_look.png")

# Walk forward while looking.
key(0x57, True); time.sleep(0.7); key(0x57, False); time.sleep(0.2)
shot(hwnd, "ed_05_after_walk.png")

# Esc releases pointer; prompt should come back and play mode must stay active.
tap(0x1B); time.sleep(0.5)
shot(hwnd, "ed_06_released.png")

# Close the editor without quitting play mode first (verifies cleanup path).
u.SetForegroundWindow(hwnd)
key(0x12, True); tap(0x73); key(0x12, False)  # Alt+F4
for _ in range(40):
    if proc.poll() is not None: break
    time.sleep(0.1)
if proc.poll() is None:
    print("WARN: editor did not close via Alt+F4; terminating"); proc.terminate()
else:
    print("EXIT_CODE", proc.returncode)
logf.close()
print("--- stdout ---")
print(open(log_path, encoding="utf-8").read())
