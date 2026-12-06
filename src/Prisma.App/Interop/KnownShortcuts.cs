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
        Win(W, Key.A, "Configuración rápida");
        Win(W, Key.B, "Ir a la bandeja");
        Win(W, Key.C, "Copilot");
        Win(W, Key.D, "Mostrar escritorio");
        Win(W, Key.E, "Explorador de archivos");
        Win(W, Key.F, "Centro de opiniones");
        Win(W, Key.G, "Game Bar");
        Win(W, Key.H, "Dictado");
        Win(W, Key.I, "Configuración");
        Win(W, Key.K, "Transmitir");
        Win(W, Key.L, "Bloquear el equipo");
        Win(W, Key.M, "Minimizar todo");
        Win(W, Key.N, "Notificaciones");
        Win(W, Key.O, "Bloquear rotación");
        Win(W, Key.P, "Proyectar");
        Win(W, Key.Q, "Buscar");
        Win(W, Key.R, "Ejecutar");
        Win(W, Key.S, "Buscar");
        Win(W, Key.T, "Recorrer la barra de tareas");
        Win(W, Key.U, "Accesibilidad");
        Win(W, Key.V, "Historial del portapapeles");
        Win(W, Key.W, "Widgets");
        Win(W, Key.X, "Menú de vínculo rápido");
        Win(W, Key.Z, "Diseños de acoplamiento");
        Win(W, Key.Tab, "Vista de tareas");
        Win(W, Key.Space, "Cambiar idioma de entrada");
        Win(W | C, Key.Space, "Idioma de entrada anterior");
        Win(W, Key.Home, "Minimizar las demás ventanas");
        Win(W, Key.Pause, "Información del sistema");
        Win(W, Key.Escape, "Cerrar la lupa");
        Win(W, Key.OemPlus, "Lupa (acercar)");
        Win(W, Key.Add, "Lupa (acercar)");
        Win(W, Key.OemMinus, "Lupa (alejar)");
        Win(W, Key.Subtract, "Lupa (alejar)");
        Win(W, Key.OemPeriod, "Panel de emojis");
        Win(W, Key.OemSemicolon, "Panel de emojis");
        Win(W, Key.OemComma, "Vistazo al escritorio");
        Win(W, Key.PrintScreen, "Captura de pantalla");
        Win(W | S, Key.S, "Recorte de pantalla");
        Win(W | S, Key.R, "Grabar un recorte");
        Win(W | S, Key.M, "Restaurar ventanas minimizadas");
        Win(W | S, Key.Left, "Mover ventana a otro monitor");
        Win(W | S, Key.Right, "Mover ventana a otro monitor");
        Win(W | S, Key.Up, "Estirar ventana verticalmente");
        Win(W | S, Key.Down, "Restaurar/minimizar ventana");
        Win(W | S, Key.V, "Recorrer notificaciones");
        Win(W, Key.Left, "Acoplar ventana a la izquierda");
        Win(W, Key.Right, "Acoplar ventana a la derecha");
        Win(W, Key.Up, "Maximizar ventana");
        Win(W, Key.Down, "Restaurar/minimizar ventana");
        Win(W | C, Key.D, "Nuevo escritorio virtual");
        Win(W | C, Key.F4, "Cerrar escritorio virtual");
        Win(W | C, Key.Left, "Escritorio virtual anterior");
        Win(W | C, Key.Right, "Escritorio virtual siguiente");
        Win(W | C, Key.Enter, "Narrador");
        Win(W | C, Key.C, "Filtros de color");
        Win(W | C, Key.N, "Configuración del Narrador");
        Win(W | C, Key.O, "Teclado en pantalla");
        Win(W | C | S, Key.B, "Reiniciar el controlador de video");
        Win(W | A, Key.R, "Grabar pantalla (Game Bar)");
        Win(W | A, Key.G, "Grabar lo último (Game Bar)");
        Win(W | A, Key.PrintScreen, "Captura de ventana (Game Bar)");
        Win(W | A, Key.B, "Activar/desactivar HDR");
        Win(W | A, Key.D, "Fecha y hora");
        Win(W | A, Key.K, "Silenciar micrófono");
        for (var k = Key.D1; k <= Key.D9; k++)
        {
            Win(W, k, "Abrir app de la barra de tareas");
            Win(W | S, k, "Nueva ventana de app de la barra");
            Win(W | C, k, "Última ventana de app de la barra");
            Win(W | A, k, "Lista de saltos de la barra");
        }
        Win(A, Key.Tab, "Cambiar de ventana");
        Win(A | S, Key.Tab, "Cambiar de ventana");
        Win(C | A, Key.Tab, "Cambiar de ventana");
        Win(A, Key.Escape, "Recorrer ventanas");
        Win(A, Key.F4, "Cerrar ventana");
        Win(A, Key.Space, "Menú de la ventana");
        Win(A, Key.PrintScreen, "Captura de la ventana");
        Win(C, Key.Escape, "Menú Inicio");
        Win(C | S, Key.Escape, "Administrador de tareas");
        Win(C | A, Key.Delete, "Pantalla de seguridad");

        // ---- comunes en apps (Prisma los intercepta en todas)
        App(A, Key.Left, "Atrás");
        App(A, Key.Right, "Adelante");
        App(A, Key.Up, "Subir de carpeta");
        App(A, Key.Home, "Página de inicio");
        App(A, Key.Enter, "Propiedades / pantalla completa");
        App(A, Key.D, "Barra de direcciones");
        App(C, Key.A, "Seleccionar todo");
        App(C, Key.C, "Copiar");
        App(C, Key.V, "Pegar");
        App(C, Key.X, "Cortar");
        App(C, Key.Z, "Deshacer");
        App(C, Key.Y, "Rehacer");
        App(C, Key.S, "Guardar");
        App(C, Key.O, "Abrir");
        App(C, Key.N, "Nuevo");
        App(C, Key.P, "Imprimir");
        App(C, Key.F, "Buscar");
        App(C, Key.H, "Reemplazar / historial");
        App(C, Key.W, "Cerrar pestaña");
        App(C, Key.T, "Nueva pestaña");
        App(C, Key.R, "Recargar");
        App(C, Key.L, "Barra de direcciones");
        App(C, Key.D, "Agregar a favoritos");
        App(C, Key.Tab, "Pestaña siguiente");
        App(C | S, Key.Tab, "Pestaña anterior");
        App(C | S, Key.T, "Reabrir pestaña cerrada");
        App(C | S, Key.N, "Nueva ventana privada / carpeta");
        App(C | S, Key.V, "Pegar sin formato");
        App(C | S, Key.Z, "Rehacer");
        App(C, Key.OemPlus, "Acercar");
        App(C, Key.Add, "Acercar");
        App(C, Key.OemMinus, "Alejar");
        App(C, Key.Subtract, "Alejar");
        App(C, Key.D0, "Restablecer zoom");
        App(C, Key.Left, "Palabra anterior");
        App(C, Key.Right, "Palabra siguiente");
        App(C, Key.Up, "Párrafo anterior");
        App(C, Key.Down, "Párrafo siguiente");
        App(C, Key.Home, "Ir al inicio");
        App(C, Key.End, "Ir al final");
        App(C, Key.Back, "Borrar palabra");
        App(C, Key.Delete, "Borrar palabra");
        App(C | S, Key.Left, "Seleccionar palabra");
        App(C | S, Key.Right, "Seleccionar palabra");
        App(C | S, Key.Home, "Seleccionar hasta el inicio");
        App(C | S, Key.End, "Seleccionar hasta el final");
        App(S, Key.Left, "Seleccionar texto");
        App(S, Key.Right, "Seleccionar texto");
        App(S, Key.Up, "Seleccionar texto");
        App(S, Key.Down, "Seleccionar texto");
        App(S, Key.Home, "Seleccionar hasta el inicio de línea");
        App(S, Key.End, "Seleccionar hasta el final de línea");
        App(S, Key.Delete, "Eliminar sin papelera");
        App(S, Key.F10, "Menú contextual");
        App(S, Key.Tab, "Campo anterior");
        App(S, Key.Enter, "Salto de línea");
        return t;
    }
}
