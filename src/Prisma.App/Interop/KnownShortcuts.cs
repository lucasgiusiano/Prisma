using System.Windows.Input;

namespace Prisma.App.Interop;

/// <summary>
/// Atajos conocidos de Windows y de uso común en apps. RegisterHotKey no los detecta todos
/// (muchos los maneja el shell o cada app por su cuenta), así que se comparan contra esta tabla.
/// </summary>
public static class KnownShortcuts
{
    public sealed record Entry(string Action, bool IsWindows);

    private static readonly Dictionary<Hotkey, Entry> Table = Build();

    public static Entry? Find(Hotkey hk) => Table.TryGetValue(hk, out var e) ? e : null;

    private static Dictionary<Hotkey, Entry> Build()
    {
        const ModifierKeys W = ModifierKeys.Windows, C = ModifierKeys.Control, A = ModifierKeys.Alt, S = ModifierKeys.Shift;
        var t = new Dictionary<Hotkey, Entry>();
        void Win(ModifierKeys m, Key k, string action) => t[new Hotkey(m, k)] = new Entry(action, true);
        void App(ModifierKeys m, Key k, string action) => t.TryAdd(new Hotkey(m, k), new Entry(action, false));

        // ---- Windows (shell)
        Win(W, Key.A, L.T("Configuración rápida"));
        Win(W, Key.B, L.T("Ir a la bandeja"));
        Win(W, Key.C, L.T("Copilot"));
        Win(W, Key.D, L.T("Mostrar escritorio"));
        Win(W, Key.E, L.T("Explorador de archivos"));
        Win(W, Key.F, L.T("Centro de opiniones"));
        Win(W, Key.G, L.T("Game Bar"));
        Win(W, Key.H, L.T("Dictado"));
        Win(W, Key.I, L.T("Configuración"));
        Win(W, Key.K, L.T("Transmitir"));
        Win(W, Key.L, L.T("Bloquear el equipo"));
        Win(W, Key.M, L.T("Minimizar todo"));
        Win(W, Key.N, L.T("Notificaciones"));
        Win(W, Key.O, L.T("Bloquear rotación"));
        Win(W, Key.P, L.T("Proyectar"));
        Win(W, Key.Q, L.T("Buscar"));
        Win(W, Key.R, L.T("Ejecutar"));
        Win(W, Key.S, L.T("Buscar"));
        Win(W, Key.T, L.T("Recorrer la barra de tareas"));
        Win(W, Key.U, L.T("Accesibilidad"));
        Win(W, Key.V, L.T("Historial del portapapeles"));
        Win(W, Key.W, L.T("Widgets"));
        Win(W, Key.X, L.T("Menú de vínculo rápido"));
        Win(W, Key.Z, L.T("Diseños de acoplamiento"));
        Win(W, Key.Tab, L.T("Vista de tareas"));
        Win(W, Key.Space, L.T("Cambiar idioma de entrada"));
        Win(W | C, Key.Space, L.T("Idioma de entrada anterior"));
        Win(W, Key.Home, L.T("Minimizar las demás ventanas"));
        Win(W, Key.Pause, L.T("Información del sistema"));
        Win(W, Key.Escape, L.T("Cerrar la lupa"));
        Win(W, Key.OemPlus, L.T("Lupa (acercar)"));
        Win(W, Key.Add, L.T("Lupa (acercar)"));
        Win(W, Key.OemMinus, L.T("Lupa (alejar)"));
        Win(W, Key.Subtract, L.T("Lupa (alejar)"));
        Win(W, Key.OemPeriod, L.T("Panel de emojis"));
        Win(W, Key.OemSemicolon, L.T("Panel de emojis"));
        Win(W, Key.OemComma, L.T("Vistazo al escritorio"));
        Win(W, Key.PrintScreen, L.T("Captura de pantalla"));
        Win(W | S, Key.S, L.T("Recorte de pantalla"));
        Win(W | S, Key.R, L.T("Grabar un recorte"));
        Win(W | S, Key.M, L.T("Restaurar ventanas minimizadas"));
        Win(W | S, Key.Left, L.T("Mover ventana a otro monitor"));
        Win(W | S, Key.Right, L.T("Mover ventana a otro monitor"));
        Win(W | S, Key.Up, L.T("Estirar ventana verticalmente"));
        Win(W | S, Key.Down, L.T("Restaurar/minimizar ventana"));
        Win(W | S, Key.V, L.T("Recorrer notificaciones"));
        Win(W, Key.Left, L.T("Acoplar ventana a la izquierda"));
        Win(W, Key.Right, L.T("Acoplar ventana a la derecha"));
        Win(W, Key.Up, L.T("Maximizar ventana"));
        Win(W, Key.Down, L.T("Restaurar/minimizar ventana"));
        Win(W | C, Key.D, L.T("Nuevo escritorio virtual"));
        Win(W | C, Key.F4, L.T("Cerrar escritorio virtual"));
        Win(W | C, Key.Left, L.T("Escritorio virtual anterior"));
        Win(W | C, Key.Right, L.T("Escritorio virtual siguiente"));
        Win(W | C, Key.Enter, L.T("Narrador"));
        Win(W | C, Key.C, L.T("Filtros de color"));
        Win(W | C, Key.N, L.T("Configuración del Narrador"));
        Win(W | C, Key.O, L.T("Teclado en pantalla"));
        Win(W | C | S, Key.B, L.T("Reiniciar el controlador de video"));
        Win(W | A, Key.R, L.T("Grabar pantalla (Game Bar)"));
        Win(W | A, Key.G, L.T("Grabar lo último (Game Bar)"));
        Win(W | A, Key.PrintScreen, L.T("Captura de ventana (Game Bar)"));
        Win(W | A, Key.B, L.T("Activar/desactivar HDR"));
        Win(W | A, Key.D, L.T("Fecha y hora"));
        Win(W | A, Key.K, L.T("Silenciar micrófono"));
        for (var k = Key.D1; k <= Key.D9; k++)
        {
            Win(W, k, L.T("Abrir app de la barra de tareas"));
            Win(W | S, k, L.T("Nueva ventana de app de la barra"));
            Win(W | C, k, L.T("Última ventana de app de la barra"));
            Win(W | A, k, L.T("Lista de saltos de la barra"));
        }
        Win(A, Key.Tab, L.T("Cambiar de ventana"));
        Win(A | S, Key.Tab, L.T("Cambiar de ventana"));
        Win(C | A, Key.Tab, L.T("Cambiar de ventana"));
        Win(A, Key.Escape, L.T("Recorrer ventanas"));
        Win(A, Key.F4, L.T("Cerrar ventana"));
        Win(A, Key.Space, L.T("Menú de la ventana"));
        Win(A, Key.PrintScreen, L.T("Captura de la ventana"));
        Win(C, Key.Escape, L.T("Menú Inicio"));
        Win(C | S, Key.Escape, L.T("Administrador de tareas"));
        Win(C | A, Key.Delete, L.T("Pantalla de seguridad"));

        // ---- comunes en apps (Prisma los intercepta en todas)
        App(A, Key.Left, L.T("Atrás"));
        App(A, Key.Right, L.T("Adelante"));
        App(A, Key.Up, L.T("Subir de carpeta"));
        App(A, Key.Home, L.T("Página de inicio"));
        App(A, Key.Enter, L.T("Propiedades / pantalla completa"));
        App(A, Key.D, L.T("Barra de direcciones"));
        App(C, Key.A, L.T("Seleccionar todo"));
        App(C, Key.C, L.T("Copiar"));
        App(C, Key.V, L.T("Pegar"));
        App(C, Key.X, L.T("Cortar"));
        App(C, Key.Z, L.T("Deshacer"));
        App(C, Key.Y, L.T("Rehacer"));
        App(C, Key.S, L.T("Guardar"));
        App(C, Key.O, L.T("Abrir"));
        App(C, Key.N, L.T("Nuevo"));
        App(C, Key.P, L.T("Imprimir"));
        App(C, Key.F, L.T("Buscar"));
        App(C, Key.H, L.T("Reemplazar / historial"));
        App(C, Key.W, L.T("Cerrar pestaña"));
        App(C, Key.T, L.T("Nueva pestaña"));
        App(C, Key.R, L.T("Recargar"));
        App(C, Key.L, L.T("Barra de direcciones"));
        App(C, Key.D, L.T("Agregar a favoritos"));
        App(C, Key.Tab, L.T("Pestaña siguiente"));
        App(C | S, Key.Tab, L.T("Pestaña anterior"));
        App(C | S, Key.T, L.T("Reabrir pestaña cerrada"));
        App(C | S, Key.N, L.T("Nueva ventana privada / carpeta"));
        App(C | S, Key.V, L.T("Pegar sin formato"));
        App(C | S, Key.Z, L.T("Rehacer"));
        App(C, Key.OemPlus, L.T("Acercar"));
        App(C, Key.Add, L.T("Acercar"));
        App(C, Key.OemMinus, L.T("Alejar"));
        App(C, Key.Subtract, L.T("Alejar"));
        App(C, Key.D0, L.T("Restablecer zoom"));
        App(C, Key.Left, L.T("Palabra anterior"));
        App(C, Key.Right, L.T("Palabra siguiente"));
        App(C, Key.Up, L.T("Párrafo anterior"));
        App(C, Key.Down, L.T("Párrafo siguiente"));
        App(C, Key.Home, L.T("Ir al inicio"));
        App(C, Key.End, L.T("Ir al final"));
        App(C, Key.Back, L.T("Borrar palabra"));
        App(C, Key.Delete, L.T("Borrar palabra"));
        App(C | S, Key.Left, L.T("Seleccionar palabra"));
        App(C | S, Key.Right, L.T("Seleccionar palabra"));
        App(C | S, Key.Home, L.T("Seleccionar hasta el inicio"));
        App(C | S, Key.End, L.T("Seleccionar hasta el final"));
        App(S, Key.Left, L.T("Seleccionar texto"));
        App(S, Key.Right, L.T("Seleccionar texto"));
        App(S, Key.Up, L.T("Seleccionar texto"));
        App(S, Key.Down, L.T("Seleccionar texto"));
        App(S, Key.Home, L.T("Seleccionar hasta el inicio de línea"));
        App(S, Key.End, L.T("Seleccionar hasta el final de línea"));
        App(S, Key.Delete, L.T("Eliminar sin papelera"));
        App(S, Key.F10, L.T("Menú contextual"));
        App(S, Key.Tab, L.T("Campo anterior"));
        App(S, Key.Enter, L.T("Salto de línea"));
        return t;
    }
}
