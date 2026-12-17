# Avisos de terceros

Prisma se distribuye con la [licencia MIT](LICENSE). Este archivo lista lo que no es código propio y viaja con la app o se usa para compilarla.

## Incluido en la app

| Componente | Uso | Licencia |
|---|---|---|
| [.NET](https://github.com/dotnet/runtime) y `System.Management` | Runtime y consultas WMI (brillo de notebooks) | MIT, © .NET Foundation and Contributors |
| [C#/WinRT](https://github.com/microsoft/CsWinRT) (`Microsoft.Windows.SDK.NET.dll`) | Proyección de las APIs de WinRT (OCR, etc.) | MIT, © Microsoft Corporation |
| [C++/WinRT](https://github.com/microsoft/cppwinrt) | Encabezados con los que se compila `PrismaExplorerTap.dll` | MIT, © Microsoft Corporation |

## Solo para compilar y probar

| Componente | Licencia |
|---|---|
| [xUnit](https://github.com/xunit/xunit) | Apache 2.0 |
| [Microsoft.NET.Test.Sdk](https://github.com/microsoft/vstest) | MIT |

## Proyectos que sirvieron de referencia

Prisma reimplementa funciones que antes resolvían estas apps. No incluye ni deriva código de ellas: usa las mismas APIs de Windows, documentadas o no, y lee el formato de configuración de TranslucentTB por compatibilidad. Gracias a sus autores por mostrar que se podía.

- [TranslucentTB](https://github.com/TranslucentTB/TranslucentTB) (GPL-3.0)
- [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray) (MIT)
- [SoundSwitch](https://github.com/Belphemur/SoundSwitch) (GPL-3.0)
- [EarTrumpet](https://github.com/File-New-Project/EarTrumpet) (MIT)
- [PowerToys](https://github.com/microsoft/PowerToys) (MIT)

Los nombres de esos productos son marcas de sus dueños. Prisma no está afiliado a ninguno de ellos.

## Íconos

La interfaz usa la fuente Segoe Fluent Icons que trae Windows 11. No se distribuye con Prisma.
