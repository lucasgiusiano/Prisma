# Ficha de la Store — español

Texto para Partner Center → Prisma → Envío → Listas de Store → Español. Las imágenes están en esta carpeta (las genera `../make_mockups.py` a partir de capturas de la app).

## Descripción

Prisma junta en una sola app de bandeja siete herramientas que en Windows suelen ser programas separados.

• Barra de tareas: transparente, con desenfoque, acrílica u opaca. Cambia sola según lo que haya en pantalla: escritorio vacío, ventana maximizada, Inicio o búsqueda abiertos, ahorro de batería. Importa la configuración de TranslucentTB.
• Brillo: controlá el brillo de todos tus monitores, también los externos (DDC/CI), desde la bandeja o con atajos. Guardá niveles como Día, Tarde y Noche y programalos por horario.
• Audio: cambiá de salida o de micrófono con un clic, con atajos de teclado, y ajustá el volumen de cada app.
• Selector de color: tomá cualquier color de la pantalla con lupa y copialo en HEX, RGB, HSL, HSV o CMYK.
• Extraer texto: marcá una zona de la pantalla y el texto queda en el portapapeles. Usa el reconocimiento de texto de Windows: no se conecta a internet.
• Mantener despierto: evitá que la PC se suspenda por 30 minutos, unas horas o sin límite.
• Panel rápido: brillo, audio y herramientas a un clic del ícono de la bandeja.

Prisma es gratis, de código abierto (licencia MIT) y no recopila datos: no tiene cuentas, publicidad ni estadísticas de uso. Toda la configuración queda en tu PC.

Requisitos: Windows 10 o 11 de 64 bits. La transparencia completa de la barra está pensada para Windows 11.

## Características (una por línea)

Barra de tareas transparente, con desenfoque, acrílica u opaca
Apariencia automática según lo que haya en pantalla
Brillo de todos los monitores, también los externos (DDC/CI)
Niveles de brillo con horarios
Cambio rápido de salida y micrófono, con atajos
Volumen por aplicación
Selector de color con lupa (HEX, RGB, HSL, HSV, CMYK)
Extraer texto de cualquier parte de la pantalla, sin internet
Mantener la PC despierta
Panel rápido desde la bandeja
Importa la configuración de TranslucentTB
Gratis, de código abierto y sin recopilar datos

## Términos de búsqueda (máx. 7)

barra de tareas transparente
brillo monitor
cambiar salida de audio
selector de color
extraer texto
mantener despierto
mezclador de volumen

## Otros datos

- Sitio web: https://prisma.lucasgiusiano.uy
- Contacto de soporte: https://github.com/lucasgiusiano/Prisma/issues
- Política de privacidad: https://prisma.lucasgiusiano.uy/privacidad
- Derechos de autor: © 2026 Lucas Giusiano
- Categoría: Utilidades y herramientas

## Notas para la certificación

Prisma is a desktop (full trust) tray app that customizes the Windows 11 taskbar, monitor brightness and audio. To make the taskbar transparent on Windows 11 it loads its own DLL (PrismaExplorerTap.dll, shipped in the package) into explorer.exe using the public XAML Diagnostics API (InitializeXamlDiagnosticsEx), the same technique used by TranslucentTB in the Store. The DLL only changes the taskbar's XAML background; it can be turned off in Settings → Taskbar. runFullTrust is required for Win32 APIs (DDC/CI brightness, Core Audio, global hotkeys). The app collects no data and makes no network requests. No account or test credentials are needed.
