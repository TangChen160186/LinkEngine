import ctypes, ctypes.wintypes as wt, subprocess, time, os
from PIL import ImageGrab
u=ctypes.windll.user32; u.SetProcessDPIAware()
ROOT=r"E:/LinkEngine"; OUT=os.path.join(ROOT,".workbuddy-ai","playtest")
EXE=os.path.join(ROOT,r"src\LinkEngine.Player\bin\Debug\net11.0\LinkEngine.Player.exe"); PROJECT=os.path.join(ROOT,"samples","StarterProject")
EnumProc=ctypes.WINFUNCTYPE(ctypes.c_bool,wt.HWND,wt.LPARAM)
def find(sub):
    res=[]
    def cb(h,l):
        if u.IsWindowVisible(h):
            b=ctypes.create_unicode_buffer(256); u.GetWindowTextW(h,b,256)
            if sub.lower() in b.value.lower(): res.append(h)
        return True
    u.EnumWindows(EnumProc(cb),0); return res[0] if res else None
def rect(h):
    rc=wt.RECT(); u.GetClientRect(h,ctypes.byref(rc)); pt=wt.POINT(0,0); u.ClientToScreen(h,ctypes.byref(pt)); return pt.x,pt.y,rc.right,rc.bottom
p=subprocess.Popen([EXE,"--project",PROJECT,"--scene","FPSRange","--width","1280","--height","720","--no-vsync"],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
hw=None
for _ in range(80):
    time.sleep(0.15); hw=find("LinkEngine Player")
    if hw: break
u.ShowWindow(hw,9); u.SetForegroundWindow(hw); time.sleep(1.2)
x,y,w,h=rect(hw); cx,cy=x+w//2,y+h//2
u.SetCursorPos(cx,cy); time.sleep(0.1); u.mouse_event(2,0,0,0,0); time.sleep(0.06); u.mouse_event(4,0,0,0,0); time.sleep(0.6)
u.mouse_event(2,0,0,0,0); time.sleep(0.03)
img=ImageGrab.grab(bbox=(x,y,x+w,y+h)); img.save(os.path.join(OUT,"play_flash_try1.png"))
u.mouse_event(4,0,0,0,0)
time.sleep(0.3)
u.keybd_event(0x1B,0,0,0); u.keybd_event(0x1B,0,2,0); time.sleep(0.3)
u.keybd_event(0x1B,0,0,0); u.keybd_event(0x1B,0,2,0); time.sleep(0.5)
if p.poll() is None: p.terminate()
print("done", Image.open(os.path.join(OUT,"play_flash_try1.png")).size)
