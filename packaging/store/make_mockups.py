"""Genera los mockups de la ficha de la Store con Edge sin interfaz.
Uso: python make_mockups.py <carpeta_raw> <logo.svg> <salida>
Los textos de las capturas están en español. Para otro idioma, poné en <salida> un
textos.json con siete pares [título, texto], en el orden de `slides` (el título
admite <br> y <span> para el degradé)."""
import json, pathlib, subprocess, sys

raw, logo, out = map(pathlib.Path, sys.argv[1:4])
out.mkdir(parents=True, exist_ok=True)
work = out / "_html"
work.mkdir(exist_ok=True)
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"

CSS = """
*{box-sizing:border-box;margin:0}
html,body{width:%(w)dpx;height:%(h)dpx;overflow:hidden}
body{background:#121214;color:#f3f3f5;font-family:"Segoe UI Variable Display","Segoe UI",sans-serif;position:relative}
.glow{position:absolute;inset:0;background:
 radial-gradient(900px 600px at 88%% 18%%,rgba(143,140,255,.38),transparent 65%%),
 radial-gradient(700px 520px at 70%% 100%%,rgba(255,122,198,.22),transparent 70%%),
 radial-gradient(640px 520px at 6%% 0%%,rgba(125,227,255,.18),transparent 70%%)}
.grain{position:absolute;inset:0;opacity:.05;background-image:radial-gradient(#fff 1px,transparent 1px);background-size:3px 3px}
.beam{position:absolute;height:3px;width:1400px;left:-200px;top:%(beam)dpx;transform:rotate(-8deg);
 background:linear-gradient(90deg,transparent,#7DE3FF 30%%,#8F8CFF 55%%,#FF7AC6 80%%,transparent);filter:blur(1px);opacity:.55}
.text{position:absolute;left:110px;top:50%%;transform:translateY(-50%%);width:560px}
.kicker{display:flex;align-items:center;gap:14px;font:600 22px "Segoe UI Variable Text","Segoe UI";color:#b8b8c4;letter-spacing:.02em;margin-bottom:28px}
.kicker img{width:40px;height:40px}
h1{font-size:68px;line-height:1.04;letter-spacing:-.035em;font-weight:650}
h1 span{background:linear-gradient(110deg,#7DE3FF,#8F8CFF 45%%,#FF7AC6);-webkit-background-clip:text;color:transparent}
p{margin-top:28px;font:400 26px/1.45 "Segoe UI Variable Text","Segoe UI";color:#b8b8c4}
.win{position:absolute;border-radius:12px;overflow:hidden;box-shadow:0 0 0 1px rgba(255,255,255,.10),0 50px 120px -30px rgba(0,0,0,.9),0 0 120px -40px rgba(143,140,255,.7)}
.win img{display:block;width:100%%}
.panel{position:absolute;border-radius:12px;overflow:hidden;box-shadow:0 0 0 1px rgba(255,255,255,.14),0 40px 90px -20px rgba(0,0,0,.95)}
.panel img{display:block;width:100%%}
.center{position:absolute;inset:0;display:grid;place-items:center}
"""

def page(name, w, h, body, beam=300, scale=1):
    html = f"<!doctype html><meta charset=utf-8><style>{CSS % dict(w=w, h=h, beam=beam)}</style><div class=glow></div><div class=grain></div><div class=beam></div>{body}"
    f = work / f"{name}.html"
    f.write_text(html, encoding="utf-8")
    png = out / f"{name}.png"
    subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", f"--force-device-scale-factor={scale}",
                    f"--window-size={w},{h}", f"--screenshot={png}", f.as_uri()], check=True, capture_output=True)
    print(png.name)

L = logo.as_uri()
def img(n): return (raw / n).as_uri()

def slide(name, title, text, shot, panel=False):
    win = f'<div class=win style="left:740px;top:150px;width:1110px"><img src="{img(shot)}"></div>'
    pan = f'<div class=panel style="left:1530px;top:330px;width:330px"><img src="{img("09-panel.png")}"></div>' if panel else ""
    if panel: win = win.replace("left:740px", "left:700px").replace("width:1110px", "width:1010px")
    body = f'<div class=text><div class=kicker><img src="{L}">Prisma</div><h1>{title}</h1><p>{text}</p></div>{win}{pan}'
    page(name, 1920, 1080, body)

slides = [
    ("01", "Siete apps de Windows.<br><span>Una sola.</span>",
     "Barra de tareas, brillo, audio, selector de color, extraer texto y mantener despierto, en una app liviana.",
     "01-inicio.png", True),
    ("02", "Tu barra de tareas,<br><span>a tu manera.</span>",
     "Transparente, con desenfoque, acrílica u opaca. Cambia sola según lo que haya en pantalla.",
     "02-barra-de-tareas.png", False),
    ("03", "El brillo de todos<br><span>tus monitores.</span>",
     "También los externos, por DDC/CI. Con niveles y horarios: día, tarde y noche.",
     "03-brillo.png", True),
    ("04", "El audio,<br><span>bajo control.</span>",
     "Cambiá de salida o de micrófono con un clic y ajustá el volumen de cada app.",
     "04-audio.png", False),
    ("05", "Cualquier color<br><span>de la pantalla.</span>",
     "Con lupa y atajo de teclado. Copialo en HEX, RGB, HSL, HSV o CMYK.",
     "05-selector-de-color.png", False),
    ("06", "Copiá el texto<br><span>de cualquier imagen.</span>",
     "Marcá una zona de la pantalla y el texto queda en el portapapeles. Sin internet.",
     "06-extraer-texto.png", False),
    ("07", "Que la PC<br><span>no se duerma.</span>",
     "Por 30 minutos, unas horas o sin límite. Desde la bandeja.",
     "07-mantener-despierto.png", True),
]
custom = out / "textos.json"
if custom.exists():
    pairs = json.loads(custom.read_text(encoding="utf-8"))
    assert len(pairs) == len(slides), f"textos.json tiene {len(pairs)} pares y hacen falta {len(slides)}"
    slides = [(n, t2, x2, s, p) for (n, _, _, s, p), (t2, x2) in zip(slides, pairs)]
for n, t, x, s, p in slides:
    slide(f"captura-{n}", t, x, s, p)

# Imágenes de presentación de la ficha (sin texto en la de 16:9, como pide la Store)
hero = (f'<div class=win style="left:420px;top:140px;width:1080px;transform:perspective(2400px) rotateY(-10deg)"><img src="{img("02-barra-de-tareas.png")}"></div>'
        f'<div class=panel style="left:1290px;top:260px;width:340px"><img src="{img("09-panel.png")}"></div>'
        f'<img src="{L}" style="position:absolute;left:190px;top:390px;width:300px;filter:drop-shadow(0 30px 60px rgba(143,140,255,.6))">')
page("hero-16x9", 1920, 1080, hero, beam=560, scale=2)
page("caja-1x1", 1080, 1080, f'<div class=center><img src="{L}" style="width:560px;filter:drop-shadow(0 40px 80px rgba(143,140,255,.6))"></div>', beam=640, scale=2)
page("poster-2x3", 720, 1080,
     f'<div class=center style="align-content:center;gap:40px;text-align:center"><img src="{L}" style="width:360px;margin:auto;filter:drop-shadow(0 40px 80px rgba(143,140,255,.6))">'
     f'<h1 style="font-size:96px">Prisma</h1></div>', beam=700, scale=2)
