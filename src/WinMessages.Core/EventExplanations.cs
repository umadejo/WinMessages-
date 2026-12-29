namespace WinMessages.Core;

/// <summary>Catálogo de eventos conocidos. Solo contiene lo confirmado en la documentación de Microsoft.</summary>
public static class EventExplanations
{
    private const string Learn = "https://learn.microsoft.com/en-us/";
    private const string Reboots = Learn + "troubleshoot/windows-server/performance/troubleshoot-unexpected-reboots-system-event-logs";
    private const string PowerLoss = Learn + "troubleshoot/windows-client/performance/event-id-41-restart";
    private const string DiskErrors = Learn + "troubleshoot/windows-server/backup-and-storage/troubleshoot-data-corruption-and-disk-errors";
    private const string StorageTimeouts = Learn + "archive/blogs/ntdebugging/understanding-storage-timeouts-and-event-129-errors";
    private const string Installer = Learn + "windows/win32/msi/event-logging";
    private const string Archive = Learn + "previous-versions/windows/it-pro/windows-server-2008-R2-and-2008/";
    private const string Auditing = Learn + "previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-";

    private const string Services = "Service Control Manager";
    private const string Security = "Microsoft-Windows-Security-Auditing";

    // En PowerShell, "sc" a secas es otra orden, que escribe archivos: hay que poner sc.exe.
    private static string ServiceState =>
        Tr("Consulta su estado y su código de salida con: sc.exe query NOMBRE (el nombre interno del servicio).");

    private static string ErrorCode => Tr("Si da un código de error de cuatro cifras, mira qué significa con: net helpmsg CÓDIGO.");
    private static string NearbyServices => Tr("Busca otros eventos de Service Control Manager a la misma hora.");

    private static readonly PerLanguage<IReadOnlyList<EventExplanation>> AllTable = new(() =>
    [
        // Arranque y apagado
        new("Microsoft-Windows-Kernel-Power", 41, Attention.Review,
            Tr("El equipo se reinició sin haberse apagado bien antes: dejó de responder, falló o se quedó sin corriente."),
            [
                Tr("Mira el primer dato del evento, BugcheckCode (en la ventana, pestaña Datos): si no es 0, hubo un error grave de Windows, con ese código en decimal."),
                Tr("Si es 0, piensa en un corte de luz, el botón de encendido, la fuente de alimentación, la memoria, la temperatura o el overclocking."),
                Tr("Busca avisos y errores justo antes de la hora que indica el evento EventLog[6008]."),
            ],
            PowerLoss),
        new("EventLog", 6008, Attention.Review,
            Tr("El apagado anterior fue inesperado. Windows lo anota al volver a arrancar; el mensaje indica la hora del apagado."),
            [
                Tr("Busca Microsoft-Windows-Kernel-Power[41] y Microsoft-Windows-WER-SystemErrorReporting[1001] cerca de ese arranque."),
                Tr("Mira qué controladores, actualizaciones o programas se instalaron poco antes."),
            ],
            Reboots),
        new("Microsoft-Windows-WER-SystemErrorReporting", 1001, Attention.Review,
            Tr("El equipo se reinició tras un error grave de Windows (pantalla azul)."),
            [
                Tr("Apunta el código de error que aparece en el mensaje."),
                Tr("Mira qué controladores, actualizaciones o programas se instalaron poco antes del primer fallo."),
            ],
            Reboots),
        new("volmgr", 46, Attention.Depends,
            Tr("Windows no pudo preparar el volcado de memoria, el archivo que guarda los datos de un error grave."),
            [
                Tr("Puede aparecer simplemente porque no hay ningún archivo de volcado configurado."),
                Tr("Si además hay reinicios inesperados, revisa la configuración del archivo de paginación."),
            ],
            PowerLoss),
        new("User32", 1074, Attention.Normal,
            Tr("Un programa o un usuario pidió apagar o reiniciar el equipo. El mensaje dice qué proceso fue y el motivo."),
            [], Reboots),
        new("EventLog", 6005, Attention.Normal,
            Tr("Se inició el servicio de registro de eventos, algo que ocurre al arrancar Windows."),
            [], Reboots),
        new("EventLog", 6006, Attention.Normal,
            Tr("Windows se apagó correctamente."),
            [], PowerLoss),
        new("EventLog", 6009, Attention.Normal,
            Tr("Windows anota su versión al arrancar."),
            [], Reboots),
        new("Microsoft-Windows-Kernel-General", 12, Attention.Normal,
            Tr("El sistema operativo arrancó a la hora que indica el mensaje."),
            [], Reboots),
        new("Microsoft-Windows-Kernel-General", 13, Attention.Normal,
            Tr("El sistema operativo empezó a apagarse a la hora que indica el mensaje."),
            [], Reboots),

        // Servicios
        new(Services, 7000, Attention.Review,
            Tr("Un servicio no pudo iniciarse. El mensaje indica cuál y el error."),
            [ServiceState, ErrorCode, NearbyServices],
            Archive + "dd349365(v=ws.10)"),
        new(Services, 7001, Attention.Review,
            Tr("Un servicio no pudo iniciarse porque falló otro del que depende."),
            [Tr("Empieza por el segundo servicio que nombra el mensaje."), ServiceState, ErrorCode, NearbyServices],
            Archive + "dd349438(v=ws.10)"),
        new(Services, 7009, Attention.Review,
            Tr("Un servicio tardó demasiado en conectar al iniciarse. Por defecto, Windows espera 30 segundos."),
            [ServiceState, NearbyServices],
            Archive + "cc756342(v=ws.10)"),
        new(Services, 7011, Attention.Review,
            Tr("Un servicio tardó demasiado en responder a Windows. Por defecto, el límite es de 30 segundos."),
            [ServiceState, NearbyServices],
            Archive + "cc756319(v=ws.10)"),
        new(Services, 7022, Attention.Review,
            Tr("Un servicio se quedó bloqueado mientras se iniciaba."),
            [Tr("Mira en Servicios (services.msc) si ahora aparece en ejecución."), NearbyServices],
            Archive + "dd349362(v=ws.10)"),
        new(Services, 7023, Attention.Review,
            Tr("Un servicio se detuvo con un error, que aparece en el mensaje."),
            [ServiceState, ErrorCode, NearbyServices],
            Archive + "dd349413(v=ws.10)"),
        new(Services, 7024, Attention.Review,
            Tr("Un servicio se detuvo con un código de error propio de ese servicio, no de Windows."),
            [ServiceState, Tr("Busca el significado del código en la documentación de ese programa."), NearbyServices],
            Archive + "dd349437(v=ws.10)"),
        new(Services, 7031, Attention.Review,
            Tr("Un servicio se cerró de forma inesperada. El mensaje dice cuántas veces ha pasado y qué hará Windows, por ejemplo reiniciarlo."),
            [Tr("Mira en Servicios (services.msc) si ahora aparece en ejecución."), Tr("Busca errores del mismo programa en Application a la misma hora.")],
            Archive + "dd349397(v=ws.10)"),
        new(Services, 7034, Attention.Review,
            Tr("Un servicio se cerró de forma inesperada. El mensaje dice cuántas veces ha pasado; Windows no indica ninguna acción de recuperación."),
            [Tr("Mira en Servicios (services.msc) si ahora aparece en ejecución."), Tr("Busca errores del mismo programa en Application a la misma hora.")],
            Archive + "dd349369(v=ws.10)"),
        new(Services, 7036, Attention.Normal,
            Tr("Un servicio cambió de estado, por ejemplo a en ejecución o detenido."),
            [], Archive + "cc756308(v=ws.10)"),
        new(Services, 7040, Attention.Depends,
            Tr("Cambió el tipo de inicio de un servicio, por ejemplo de automático a manual."),
            [Tr("Si ese servicio ha dejado de iniciarse, este cambio puede ser la causa.")],
            Archive + "cc756386(v=ws.10)"),
        new(Services, 7045, Attention.Depends,
            Tr("Se instaló un servicio o un controlador nuevo. El mensaje indica su nombre y su archivo."),
            [
                Tr("Comprueba que corresponde a un programa que conoces."),
                Tr("Si empezaron los fallos después de esa hora, puede estar relacionado."),
            ],
            Reboots),

        // Discos
        new("disk", 7, Attention.Review,
            Tr("El disco tiene un bloque defectuoso. Suele ser un fallo físico."),
            [
                Tr("Asegúrate de tener copia de lo importante."),
                Tr("Pasa el programa de diagnóstico del fabricante del disco."),
            ],
            Learn + "troubleshoot/windows-server/backup-and-storage/iscsi-storage-connectivity-troubleshooting"),
        new("disk", 11, Attention.Review,
            Tr("Hubo un error en la controladora, la pieza que conecta el disco con el equipo."),
            [
                Tr("Revisa los cables y las conexiones del disco."),
                Tr("Comprueba si hay versiones nuevas del controlador y del firmware."),
            ],
            Learn + "troubleshoot/windows-server/backup-and-storage/windows-server-mpio-troubleshooting"),
        new("disk", 51, Attention.Depends,
            Tr("Hubo un error al leer o escribir en un dispositivo durante una operación de paginación."),
            [
                Tr("Puede ignorarse si coincide con haber metido un CD o DVD virgen en la grabadora mientras había un dispositivo USB conectado."),
                Tr("En otro caso, busca más eventos de disk a la misma hora y revisa el disco y sus conexiones."),
            ],
            Learn + "troubleshoot/windows-server/backup-and-storage/event-id-51-information"),
        new("disk", 153, Attention.Depends,
            Tr("El disco tardó demasiado en atender una operación y Windows la repitió."),
            [
                Tr("Alguno suelto puede ser parte del funcionamiento normal."),
                Tr("Si se repite a menudo, comprueba la salud del disco y sus conexiones."),
            ],
            Learn + "archive/blogs/ntdebugging/interpreting-event-153-errors"),
        new("disk", 157, Attention.Depends,
            Tr("Un disco que no es extraíble se desconectó de golpe."),
            [
                Tr("Si desconectaste tú un disco, o se quitó uno virtual durante una copia de seguridad, no hay que hacer nada."),
                Tr("En otro caso, asegúrate de tener copia de lo importante y revisa el disco, su cable y su alimentación."),
            ],
            DiskErrors),
        new("storahci", 129, Attention.Review,
            Tr("Un disco SATA no respondió a tiempo y Windows reinició la comunicación con él."),
            [
                Tr("Revisa la salud del disco, su cable y su alimentación."),
                Tr("Busca eventos de disk a la misma hora."),
            ],
            StorageTimeouts),
        new("stornvme", 129, Attention.Review,
            Tr("Un disco NVMe no respondió a tiempo y Windows reinició la comunicación con él."),
            [
                Tr("Revisa la salud del disco y si hay firmware nuevo del fabricante."),
                Tr("Busca eventos de disk a la misma hora."),
            ],
            StorageTimeouts),
        new("Ntfs", 55, Attention.Review,
            Tr("La estructura de archivos de un volumen está dañada."),
            [
                Tr("Asegúrate de tener copia de lo importante antes de reparar nada."),
                Tr("Como administrador, comprueba si Windows tiene el volumen marcado como dañado: fsutil dirty query C:"),
                Tr("Busca eventos de disk a la misma hora: el origen puede ser el propio disco."),
            ],
            DiskErrors),
        new("Microsoft-Windows-Ntfs", 98, Attention.Depends,
            Tr("Windows anota el estado de un volumen. Lo importante es lo que dice el mensaje."),
            [
                Tr("Si dice que el volumen está en buen estado, no hay que hacer nada."),
                Tr("Si dice que hay que desconectarlo para examinarlo por completo, hay daños: asegúrate de tener copia de lo importante."),
            ],
            DiskErrors),

        // Gráfica y otros componentes
        new("Display", 4101, Attention.Depends,
            Tr("La tarjeta gráfica tardó demasiado en responder. Windows reinició su controlador y la pantalla se recuperó."),
            [
                Tr("Uno suelto puede no tener importancia."),
                Tr("Si se repite, mira si coincide con un juego o programa concreto y si el fabricante tiene un controlador más nuevo."),
                Tr("Comprueba la temperatura de la gráfica y si tiene overclocking."),
                Tr("Muchos seguidos pueden acabar en pantalla azul: busca Microsoft-Windows-WER-SystemErrorReporting[1001]."),
            ],
            Learn + "windows-hardware/drivers/display/timeout-detection-and-recovery"),
        new("Microsoft-Windows-Kernel-PnP", 219, Attention.Depends,
            Tr("No se pudo cargar el controlador de un dispositivo. El mensaje dice cuál."),
            [
                Tr("Si solo pasa al arrancar y el dispositivo funciona después, puede ignorarse: Windows aún no estaba listo."),
                Tr("Si sigue pasando o el dispositivo no funciona, míralo en el Administrador de dispositivos (devmgmt.msc)."),
            ],
            Learn + "troubleshoot/windows-client/setup-upgrade-and-drivers/event-id-219-when-device-plugged-in-windows-system"),

        // Sistema y programas
        new("Microsoft-Windows-DistributedCOM", 10016, Attention.Normal,
            Tr("Un componente de Windows pidió acceso a otro sin tener permiso, y después lo intentó de otra forma. "
                + "Microsoft indica que es así por diseño, que no afecta al funcionamiento y que no conviene cambiar los permisos para evitarlo."),
            [], Learn + "troubleshoot/windows-client/application-management/event-10016-logged-when-accessing-dcom"),
        new("Microsoft-Windows-WindowsUpdateClient", 19, Attention.Normal,
            Tr("Una actualización se instaló correctamente."),
            [], Reboots),
        new("Microsoft-Windows-WindowsUpdateClient", 20, Attention.Review,
            Tr("Una actualización no se pudo instalar. El mensaje indica cuál y el código de error."),
            [
                Tr("Mira si después aparece el evento 19 con la misma actualización: entonces ya se instaló."),
                Tr("Si no, incluye el canal CBS y busca errores a la misma hora."),
            ],
            Learn + "troubleshoot/windows-server/installing-updates-features-roles/troubleshoot-windows-update-error-0x80070002"),
        new("Application Error", 1000, Attention.Review,
            Tr("Un programa falló y se cerró. El mensaje indica el programa, el módulo y el código de excepción."),
            [
                Tr("El módulo que aparece no siempre es el culpable."),
                Tr("Si se repite, comprueba si hay actualizaciones de ese programa y de Windows."),
            ],
            Learn + "troubleshoot/windows-server/performance/troubleshoot-application-service-crashing-behavior"),
        new("MsiInstaller", 1033, Attention.Depends,
            Tr("Terminó la instalación de un programa. El mensaje indica cuál y el código de resultado."),
            [Tr("Que termine no significa que saliera bien: mira el código, o si hay un evento 11708 a la misma hora.")],
            Installer),
        new("MsiInstaller", 1034, Attention.Depends,
            Tr("Terminó la desinstalación de un programa. El mensaje indica cuál y el código de resultado."),
            [Tr("Comprueba que reconoces la desinstalación.")],
            Installer),
        new("MsiInstaller", 11707, Attention.Normal,
            Tr("Un programa se instaló correctamente."),
            [], Installer),
        new("MsiInstaller", 11708, Attention.Review,
            Tr("Falló la instalación de un programa."),
            [Tr("Busca otros eventos de MsiInstaller a la misma hora: suelen dar más detalles.")],
            Installer),

        // Security
        new(Security, 4624, Attention.Normal,
            Tr("Se inició una sesión en este equipo. También cuentan las que abre el propio Windows."),
            [], Auditing + "4624"),
        new(Security, 4625, Attention.Depends,
            Tr("Falló un inicio de sesión."),
            [
                Tr("Un fallo suelto puede ser una contraseña mal escrita (código 0xC000006A)."),
                Tr("Muchos seguidos con usuarios que no existen (0xC0000064) pueden ser un intento de averiguar nombres de usuario."),
                Tr("Mira en el mensaje la cuenta y desde qué equipo o dirección se intentó."),
            ],
            Auditing + "4625"),
        new(Security, 4634, Attention.Normal,
            Tr("Se cerró una sesión."),
            [], Auditing + "4634"),
        new(Security, 4647, Attention.Normal,
            Tr("Un usuario pidió cerrar su sesión."),
            [], Auditing + "4647"),
        new(Security, 4648, Attention.Depends,
            Tr("Un programa intentó iniciar sesión indicando expresamente un usuario y su contraseña. "
                + "Ocurre sobre todo con tareas programadas y con \"Ejecutar como\"."),
            [Tr("Comprueba que reconoces la cuenta, el proceso y el equipo de destino.")],
            Auditing + "4648"),
        new(Security, 4672, Attention.Normal,
            Tr("Se inició una sesión con privilegios especiales. Es habitual ver muchos, porque la cuenta SYSTEM genera uno cada vez."),
            [], Auditing + "4672"),
        new(Security, 4720, Attention.Depends,
            Tr("Se creó una cuenta de usuario."),
            [Tr("Comprueba que reconoces la cuenta nueva y quién la creó.")],
            Auditing + "4720"),
        new(Security, 4740, Attention.Depends,
            Tr("Se bloqueó una cuenta de usuario."),
            [Tr("Mira desde qué equipo se bloqueó y busca eventos 4625 anteriores de la misma cuenta.")],
            Auditing + "4740"),
        new(Security, 4798, Attention.Depends,
            Tr("Un programa consultó a qué grupos locales pertenece un usuario."),
            [
                Tr("Mira en el mensaje qué programa lo hizo y con qué cuenta."),
                Tr("Desconfía si no reconoces el programa o si está fuera de las carpetas habituales, como System32 o Archivos de programa."),
            ],
            Auditing + "4798"),
        new("Microsoft-Windows-Eventlog", 1102, Attention.Review,
            Tr("Alguien borró el registro Security. Normalmente no debería aparecer."),
            [Tr("Mira en el mensaje qué cuenta lo hizo y averigua por qué.")],
            Auditing + "1102"),
    ]);

    public static IReadOnlyList<EventExplanation> All => AllTable.Value;

    private static readonly PerLanguage<Dictionary<(string Provider, int Id), EventExplanation>> ByEventTable = new(() =>
        All.ToDictionary(item => (item.Provider.ToUpperInvariant(), item.EventId)));

    /// <summary>Explicación del evento, o <c>null</c> si no es uno de los conocidos.</summary>
    public static EventExplanation? Find(EventEntry entry) =>
        entry.EventId is { } id ? ByEventTable.Value.GetValueOrDefault((entry.Provider.ToUpperInvariant(), id)) : null;

    /// <summary>Bloque final de <c>--explain</c>: cada explicación una vez, por orden de aparición.</summary>
    public static IEnumerable<string> CreateLines(IReadOnlyList<EventEntry> events)
    {
        var kinds = events.DistinctBy(entry => (entry.Provider.ToUpperInvariant(), entry.EventId)).ToList();
        var known = kinds.Select(Find).OfType<EventExplanation>().ToList();

        yield return "";
        yield return Tr("EXPLICACIONES");
        foreach (var item in known)
        {
            yield return "";
            yield return item.Title;
            foreach (var line in item.Lines)
            {
                yield return line.Length == 0 ? line : $"  {line}";
            }
        }

        if (known.Count < kinds.Count)
        {
            yield return "";
            yield return Tr($"Tipos de evento sin explicación: {kinds.Count - known.Count} de {kinds.Count}.");

            var searches = kinds.Select(entry => (Entry: entry, Address: WebSearch.For(entry))).Where(item => item.Address is not null).ToList();
            if (searches.Count > 0)
            {
                yield return "";
                yield return Tr("BUSCAR EN INTERNET");
                yield return WebSearch.Warning;
                yield return WebSearch.Privacy;
                yield return "";
                foreach (var (entry, address) in searches)
                {
                    yield return $"{LineFormatter.FormatSource(entry)}  {address!.AbsoluteUri}";
                }
            }
        }
    }
}
