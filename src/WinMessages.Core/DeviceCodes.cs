namespace WinMessages.Core;

/// <param name="Name">Nombre del código en la documentación de Microsoft.</param>
public sealed record DeviceCode(string Name, Attention Attention, string Meaning, string Check);

/// <summary>Códigos del Administrador de dispositivos. Solo los que documenta Microsoft.</summary>
/// <remarks>Los consejos solo miran: no proponen desinstalar, desactivar ni editar el Registro.</remarks>
public static class DeviceCodes
{
    public const string Source = "https://learn.microsoft.com/en-us/windows-hardware/drivers/install/device-manager-error-messages";

    private static string Driver => Tr("Comprueba si el fabricante del dispositivo o del equipo tiene un controlador más nuevo.");
    private static string Firmware => Tr("Mira si el fabricante del equipo tiene una BIOS más nueva.");
    private static string Restart => Tr("Reinicia el equipo cuando puedas y vuelve a mirar.");
    private static string Nothing => Tr("No hay que hacer nada.");

    private static readonly PerLanguage<Dictionary<int, DeviceCode>> KnownTable = new(() => new()
    {
        [1] = new("CM_PROB_NOT_CONFIGURED", Attention.Review, Tr("No tiene controlador, o está mal configurado."), Driver),
        [3] = new("CM_PROB_OUT_OF_MEMORY", Attention.Review, Tr("Su controlador puede estar dañado, o al equipo le falta memoria."),
            Tr("Mira la memoria libre en el Administrador de tareas. ") + Driver),
        [9] = new("CM_PROB_INVALID_DATA", Attention.Review, Tr("Windows no lo reconoce, porque su identificación no es válida."),
            Tr("Puede ser un fallo del propio dispositivo: consulta al fabricante.")),
        [10] = new("CM_PROB_FAILED_START", Attention.Review, Tr("El dispositivo no arranca."), Driver),
        [12] = new("CM_PROB_NORMAL_CONFLICT", Attention.Review, Tr("Le faltan recursos del equipo, o choca con otro dispositivo que usa los mismos."),
            Tr("Mira si el problema empezó al añadir otro dispositivo. ") + Firmware),
        [14] = new("CM_PROB_NEED_RESTART", Attention.Depends, Tr("No funcionará bien hasta que reinicies el equipo."), Restart),
        [16] = new("CM_PROB_PARTIAL_LOG_CONF", Attention.Review, Tr("Windows no sabe todos los recursos que usa: está configurado a medias."), Driver),
        [18] = new("CM_PROB_REINSTALL", Attention.Review, Tr("Windows indica que hay que volver a instalar su controlador."), Driver),
        [19] = new("CM_PROB_REGISTRY", Attention.Review, Tr("Su configuración en Windows está incompleta o dañada."),
            Tr("Mira si el problema empezó tras instalar o quitar un programa o un controlador.")),
        [21] = new("CM_PROB_WILL_BE_REMOVED", Attention.Depends, Tr("Windows lo está quitando. Es un estado pasajero."), Tr("Actualiza dentro de un momento. Si sigue igual, reinicia el equipo.")),
        [22] = new("CM_PROB_DISABLED", Attention.Normal, Tr("Está desactivado en el Administrador de dispositivos."),
            Tr("Si no lo usas, no hay que hacer nada. Si lo necesitas, se activa allí mismo (devmgmt.msc).")),
        [24] = new("CM_PROB_DEVICE_NOT_THERE", Attention.Review, Tr("No está conectado, no funciona bien o le falta algún controlador."),
            Tr("Revisa que esté bien conectado. ") + Driver),
        [28] = new("CM_PROB_FAILED_INSTALL", Attention.Review, Tr("No tiene los controladores instalados."), Driver),
        [29] = new("CM_PROB_HARDWARE_DISABLED", Attention.Review, Tr("Está desactivado porque la BIOS del equipo no le dio los recursos que necesita."),
            Tr("Mira en la configuración de la BIOS si está desactivado.")),
        [31] = new("CM_PROB_FAILED_ADD", Attention.Review, Tr("Windows no puede cargar los controladores que necesita."), Driver),
        [32] = new("CM_PROB_DISABLED_SERVICE", Attention.Review, Tr("El servicio de su controlador está desactivado."),
            Tr("Puede que otro programa haga su función, o que alguien lo desactivara.")),
        [33] = new("CM_PROB_TRANSLATION_FAILED", Attention.Review, Tr("Windows no puede saber qué recursos necesita."), Firmware),
        [34] = new("CM_PROB_NO_SOFTCONFIG", Attention.Review, Tr("Windows no puede saber su configuración: hay que ponerla a mano."), Tr("Consulta la documentación del dispositivo.")),
        [35] = new("CM_PROB_BIOS_TABLE", Attention.Review, Tr("La BIOS del equipo no da información suficiente para usarlo."), Firmware),
        [36] = new("CM_PROB_IRQ_TRANSLATION_FAILED", Attention.Review, Tr("El dispositivo y la BIOS no coinciden en el tipo de interrupción que usa."), Firmware),
        [37] = new("CM_PROB_FAILED_DRIVER_ENTRY", Attention.Review, Tr("Su controlador falla al iniciarse."), Driver),
        [38] = new("CM_PROB_DRIVER_FAILED_PRIOR_UNLOAD", Attention.Depends, Tr("Una copia anterior de su controlador sigue en memoria."), Restart),
        [39] = new("CM_PROB_DRIVER_FAILED_LOAD", Attention.Review, Tr("Windows no puede cargar su controlador: puede faltar o estar dañado."), Driver),
        [40] = new("CM_PROB_DRIVER_SERVICE_KEY_INVALID", Attention.Review, Tr("Los datos de su controlador en Windows faltan o están mal."), Driver),
        [41] = new("CM_PROB_LEGACY_SERVICE_NO_DEVICES", Attention.Review, Tr("El controlador se ha cargado, pero no encuentra el dispositivo."),
            Tr("Revisa que esté conectado. ") + Driver),
        [42] = new("CM_PROB_DUPLICATE_DEVICE", Attention.Depends, Tr("Windows cree que hay otro igual ya en marcha."), Restart),
        [43] = new("CM_PROB_FAILED_POST_START", Attention.Review, Tr("Windows lo ha detenido porque ha comunicado un fallo."),
            Tr("Si es externo, prueba a desconectarlo y volver a conectarlo, o en otro equipo. ") + Driver),
        [44] = new("CM_PROB_HALTED", Attention.Depends, Tr("Un programa o un servicio lo ha apagado."), Restart),
        [45] = new("CM_PROB_PHANTOM", Attention.Normal, Tr("Ahora no está conectado al equipo."), Nothing),
        [46] = new("CM_PROB_SYSTEM_SHUTDOWN", Attention.Normal, Tr("Windows se está apagando y no puede usarlo."), Nothing),
        [47] = new("CM_PROB_HELD_FOR_EJECT", Attention.Normal, Tr("Está preparado para quitarlo de forma segura, pero sigue conectado."),
            Tr("Desconéctalo. Para volver a usarlo, conéctalo otra vez.")),
        [48] = new("CM_PROB_DRIVER_BLOCKED", Attention.Review, Tr("Windows ha bloqueado su controlador porque es incompatible: se sabe que da problemas."), Driver),
        [49] = new("CM_PROB_REGISTRY_TOO_LARGE", Attention.Review, Tr("Windows no puede iniciar más dispositivos porque su base de datos de configuración es demasiado grande."),
            Tr("Suele deberse a muchos dispositivos antiguos que ya no están conectados.")),
        [50] = new("CM_PROB_SETPROPERTIES_FAILED", Attention.Review, Tr("Windows no puede aplicar todas sus propiedades."), Driver),
        [51] = new("CM_PROB_WAITING_ON_DEPENDENCY", Attention.Depends, Tr("Está esperando a que arranque otro dispositivo."), Tr("Mira si hay otro dispositivo con aviso en esta lista: puede ser la causa.")),
        [52] = new("CM_PROB_UNSIGNED_DRIVER", Attention.Review, Tr("Windows no puede comprobar la firma digital de su controlador."),
            Tr("Comprueba que el controlador venga del fabricante y si tiene uno firmado.")),
        [53] = new("CM_PROB_USED_BY_DEBUGGER", Attention.Depends, Tr("Está reservado para depurar Windows."), Tr("Solo es normal si alguien ha activado la depuración del sistema.")),
        [54] = new("CM_PROB_DEVICE_RESET", Attention.Depends, Tr("Ha fallado y se está reiniciando. Es un estado pasajero."), Tr("Actualiza dentro de un momento. Si sigue igual, reinicia el equipo.")),
        [55] = new("CM_PROB_CONSOLE_LOCKED", Attention.Depends, Tr("No puede arrancar mientras no haya una sesión iniciada, por una medida de seguridad."),
            Tr("Si el equipo es de una empresa, puede ser una norma suya.")),
        [56] = new("CM_PROB_NEED_CLASS_CONFIG", Attention.Depends, Tr("Windows aún lo está configurando. Suele ser pasajero."), Tr("Actualiza dentro de un momento.")),
        [57] = new("CM_PROB_GUEST_ASSIGNMENT_FAILED", Attention.Review, Tr("No se ha podido asignar a una máquina virtual."), Tr("Revisa la configuración de la máquina virtual que lo usa.")),
    });

    private static Dictionary<int, DeviceCode> Known => KnownTable.Value;

    public static IReadOnlyDictionary<int, DeviceCode> All => Known;

    public static DeviceCode? Find(int code) => Known.GetValueOrDefault(code);
}
