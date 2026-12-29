namespace WinMessages.Core;

/// <param name="Name">Nombre del código en la documentación de Microsoft.</param>
/// <param name="AddressParameter">Parámetro (1 a 4) que lleva la dirección de la instrucción o del controlador, o 0 si ninguno.</param>
public sealed record DumpCode(string Name, string Meaning, string Check, string Source, int AddressParameter = 0);

/// <summary>Códigos de los pantallazos azules y de los errores de los programas. Solo los que documenta Microsoft.</summary>
/// <remarks>Los consejos solo miran: no proponen reparar, desactivar ni desinstalar.</remarks>
public static class DumpCodes
{
    private const string Pages = "https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/";
    private const string StatusPage = "https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-erref/596a1078-e883-4972-9bbc-49e60bebca55";

    private static string Driver => Tr("Mira si empezó al instalar un dispositivo, un controlador o un antivirus, y si el fabricante tiene un controlador más nuevo.");
    private static string Memory => Tr("El Diagnóstico de memoria de Windows (mdsched.exe) comprueba la memoria; hace falta reiniciar.");
    private static string Events => Tr("Mira en Eventos los errores de justo antes.");
    private static string Heat => Tr("Comprueba la temperatura, los ventiladores y si hay overclocking.");
    private static string Update => Tr("Mira si hay una versión más nueva del programa y si falla siempre al hacer lo mismo.");
    private static string Install => Tr("Puede faltarle un componente o tener versiones mezcladas: mira qué pide el fabricante para instalarlo.");

    private static readonly PerLanguage<Dictionary<uint, DumpCode>> BugChecksTable = new(() => new()
    {
        [0xA] = Bug("IRQL_NOT_LESS_OR_EQUAL", Tr("Windows o un controlador usó una dirección de memoria no válida en un momento en que no podía hacerlo."), $"{Driver} {Events}", "bug-check-0xa--irql-not-less-or-equal", 4),
        [0x1A] = Bug("MEMORY_MANAGEMENT", Tr("Error grave al gestionar la memoria. Muchas de sus variantes apuntan a memoria dañada."), Memory, "bug-check-0x1a--memory-management"),
        [0x1E] = Bug("KMODE_EXCEPTION_NOT_HANDLED", Tr("Un programa del núcleo de Windows, como un controlador, tuvo un error que nadie controló."), $"{Driver} {Events}", "bug-check-0x1e--kmode-exception-not-handled", 2),
        [0x24] = Bug("NTFS_FILE_SYSTEM", Tr("Hubo un problema en ntfs.sys, que gestiona los discos NTFS. Puede deberse a un disco o a un controlador de almacenamiento dañados."), Tr($"Mira la salud del disco. {Events}"), "bug-check-0x24--ntfs-file-system"),
        [0x3B] = Bug("SYSTEM_SERVICE_EXCEPTION", Tr("Hubo un error al pasar de un programa normal al núcleo de Windows."), Driver, "bug-check-0x3b--system-service-exception", 2),
        [0x50] = Bug("PAGE_FAULT_IN_NONPAGED_AREA", Tr("Se usó memoria del sistema que no era válida. Puede deberse a un controlador, un antivirus, un disco dañado o memoria defectuosa."), $"{Driver} {Memory}", "bug-check-0x50--page-fault-in-nonpaged-area", 3),
        [0x7A] = Bug("KERNEL_DATA_INPAGE_ERROR", Tr("Windows no pudo leer del disco una parte de su memoria. Puede deberse al disco, a su cable o a la memoria."), Tr($"Mira la salud del disco y su conexión. {Memory}"), "bug-check-0x7a--kernel-data-inpage-error"),
        [0x7B] = Bug("INACCESSIBLE_BOOT_DEVICE", Tr("Windows perdió el acceso a su disco mientras arrancaba."), Tr("Mira si cambió algo del disco o el modo del controlador de discos en la BIOS."), "bug-check-0x7b--inaccessible-boot-device"),
        [0x7E] = Bug("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", Tr("Una tarea del sistema tuvo un error que nadie controló. Suele venir de un controlador o de la BIOS."), $"{Driver} {Events}", "bug-check-0x7e--system-thread-exception-not-handled", 2),
        [0x7F] = Bug("UNEXPECTED_KERNEL_MODE_TRAP", Tr("El procesador avisó de un error que Windows no pudo atender. Puede deberse a memoria defectuosa, a otro componente o al overclocking."), $"{Memory} {Heat}", "bug-check-0x7f--unexpected-kernel-mode-trap"),
        [0x9F] = Bug("DRIVER_POWER_STATE_FAILURE", Tr("Un controlador no gestionó bien un cambio de energía, como suspender o reanudar."), Tr($"Mira si pasa al suspender o apagar. {Driver}"), "bug-check-0x9f--driver-power-state-failure"),
        [0xC2] = Bug("BAD_POOL_CALLER", Tr("Una tarea del sistema pidió o liberó memoria de forma incorrecta."), $"{Driver} {Memory}", "bug-check-0xc2--bad-pool-caller"),
        [0xC4] = Bug("DRIVER_VERIFIER_DETECTED_VIOLATION", Tr("El Comprobador de controladores encontró un fallo grave en un controlador. Solo pasa si está activado."), Tr("Mira si alguien lo activó en este equipo: verifier /query dice qué controladores vigila."), "bug-check-0xc4--driver-verifier-detected-violation"),
        [0xC5] = Bug("DRIVER_CORRUPTED_EXPOOL", Tr("Se usó memoria no válida, probablemente porque un controlador había estropeado la memoria del sistema."), Driver, "bug-check-0xc5--driver-corrupted-expool", 4),
        [0xD1] = Bug("DRIVER_IRQL_NOT_LESS_OR_EQUAL", Tr("Un controlador usó memoria no válida, o que no podía usar en ese momento."), Driver, "bug-check-0xd1--driver-irql-not-less-or-equal", 4),
        [0xEF] = Bug("CRITICAL_PROCESS_DIED", Tr("Se cerró un proceso sin el que Windows no puede seguir."), $"{Events} {Driver}", "bug-check-0xef--critical-process-died"),
        [0xF4] = Bug("CRITICAL_OBJECT_TERMINATION", Tr("Se cerró de forma inesperada un proceso o una tarea que Windows necesita."), Events, "bug-check-0xf4--critical-object-termination"),
        [0xF7] = Bug("DRIVER_OVERRAN_STACK_BUFFER", Tr("Un controlador escribió más allá del espacio que tenía reservado."), Driver, "bug-check-0xf7--driver-overran-stack-buffer"),
        [0xFC] = Bug("ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY", Tr("Se intentó ejecutar una zona de memoria que no es código."), Driver, "bug-check-0xfc---attempted-execute-of-noexecute-memory"),
        [0x101] = Bug("CLOCK_WATCHDOG_TIMEOUT", Tr("Un núcleo del procesador dejó de responder."), Heat, "bug-check-0x101---clock-watchdog-timeout"),
        [0x116] = Bug("VIDEO_TDR_FAILURE", Tr("La tarjeta gráfica dejó de responder y Windows no consiguió recuperarla."), Tr($"Mira si el fabricante de la gráfica tiene un controlador más nuevo. {Heat}"), "bug-check-0x116---video-tdr-failure", 2),
        [0x117] = Bug("VIDEO_TDR_TIMEOUT_DETECTED", Tr("La tarjeta gráfica dejó de responder a tiempo. Es un aviso: este código nunca es un pantallazo."), Tr($"Mira si el fabricante de la gráfica tiene un controlador más nuevo. {Heat}"), "bug-check-0x117---video-tdr-timeout-detected", 2),
        [0x119] = Bug("VIDEO_SCHEDULER_INTERNAL_ERROR", Tr("El planificador de vídeo de Windows encontró un error grave, casi siempre comunicado por el controlador gráfico."), Tr("Mira si el fabricante de la gráfica tiene un controlador más nuevo."), "bug-check-0x119---video-scheduler-internal-error"),
        [0x124] = Bug("WHEA_UNCORRECTABLE_ERROR", Tr("Hubo un error grave de un componente físico. Puede deberse al calor, a la memoria, al procesador o al overclocking."), $"{Heat} {Memory}", "bug-check-0x124---whea-uncorrectable-error"),
        [0x133] = Bug("DPC_WATCHDOG_VIOLATION", Tr("Un controlador tuvo ocupado el procesador más tiempo del permitido."), $"{Driver} {Events}", "bug-check-0x133-dpc-watchdog-violation"),
        [0x139] = Bug("KERNEL_SECURITY_CHECK_FAILURE", Tr("Windows detectó dañada una parte importante de su propia memoria."), $"{Driver} {Events}", "bug-check-0x139--kernel-security-check-failure"),
        [0x13A] = Bug("KERNEL_MODE_HEAP_CORRUPTION", Tr("Windows detectó dañada una zona de memoria del núcleo."), Driver, "bug-check-0x13a--kernel-mode-heap-corruption"),
        [0x144] = Bug("BUGCODE_USB3_DRIVER", Tr("Hubo un error en los dispositivos USB 3 o en sus controladores."), Tr($"Mira qué había conectado por USB. {Driver}"), "bug-check-0x144--bugcode-usb3-driver"),
        [0x154] = Bug("UNEXPECTED_STORE_EXCEPTION", Tr("El almacén de memoria de Windows tuvo un error inesperado."), $"{Events} {Memory}", "bug-check-0x154--unexpected-store-exception"),
        [0x18B] = Bug("SECURE_KERNEL_ERROR", Tr("El núcleo seguro de Windows tuvo un error grave. Microsoft no indica las causas."), Events, "bug-check-0x18b--secure-kernel-error"),
        [0x1000007E] = Bug("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED_M", Tr("Lo mismo que el 0x7E: una tarea del sistema tuvo un error que nadie controló."), $"{Driver} {Events}", "bug-check-0x1000007e--system-thread-exception-not-handled-m", 2),
    });

    private static Dictionary<uint, DumpCode> BugChecks => BugChecksTable.Value;

    private static readonly PerLanguage<Dictionary<uint, DumpCode>> ExceptionsTable = new(() => new()
    {
        [0x40000015] = Status("STATUS_FATAL_APP_EXIT", Tr("El propio programa decidió cerrarse por un error grave."), Update),
        [0x80000003] = Status("STATUS_BREAKPOINT", Tr("El programa llegó a un punto de parada, de los que se usan para depurar."), Update),
        [0xC0000005] = Status("STATUS_ACCESS_VIOLATION", Tr("El programa usó una zona de memoria a la que no podía acceder."), Update),
        [0xC0000006] = Status("STATUS_IN_PAGE_ERROR", Tr("Windows no pudo traer a la memoria unos datos por un error de lectura."), Tr("Mira la salud del disco, o la conexión si el programa está en una unidad de red.")),
        [0xC0000008] = Status("STATUS_INVALID_HANDLE", Tr("El programa usó una referencia a un objeto de Windows que no era válida."), Update),
        [0xC000001D] = Status("STATUS_ILLEGAL_INSTRUCTION", Tr("El programa intentó ejecutar una instrucción que el procesador no admite."), Tr("Mira qué procesador pide el programa.")),
        [0xC0000094] = Status("STATUS_INTEGER_DIVIDE_BY_ZERO", Tr("El programa intentó dividir entre cero."), Update),
        [0xC0000096] = Status("STATUS_PRIVILEGED_INSTRUCTION", Tr("El programa intentó ejecutar una instrucción reservada a Windows."), Update),
        [0xC00000FD] = Status("STATUS_STACK_OVERFLOW", Tr("El programa agotó su pila, la memoria donde guarda las llamadas en curso."), Update),
        [0xC0000135] = Status("STATUS_DLL_NOT_FOUND", Tr("El programa no arrancó porque no encontró un fichero que necesita."), Install),
        [0xC0000139] = Status("STATUS_ENTRYPOINT_NOT_FOUND", Tr("El programa buscó en una biblioteca una función que no está."), Install),
        [0xC0000142] = Status("STATUS_DLL_INIT_FAILED", Tr("Una biblioteca del programa no pudo iniciarse."), Install),
        [0xC0000374] = Status("STATUS_HEAP_CORRUPTION", Tr("La memoria del programa estaba dañada. El fallo que la dañó suele ser anterior al cierre."), Update),
        [0xC0000409] = new("STATUS_STACK_BUFFER_OVERRUN", Tr("El programa se cerró a propósito al detectar un error grave. A pesar de su nombre, casi nunca es un desbordamiento de memoria."), Update,
            "https://devblogs.microsoft.com/oldnewthing/20190108-00/?p=100655"),
        [0xC0000420] = Status("STATUS_ASSERTION_FAILURE", Tr("No se cumplió una comprobación interna del programa."), Update),
        [0xE0434352] = new("CLR", Tr("Un programa hecho con .NET tuvo un error que no controló."), Tr("Mira en Eventos si hay uno de .NET Runtime a la misma hora: suele decir cuál fue."),
            "https://learn.microsoft.com/en-us/shows/inside/e0434352"),
        [0xE06D7363] = new("C++", Tr("Un programa hecho con C++ tuvo un error que no controló."), Update, "https://devblogs.microsoft.com/oldnewthing/20100730-00/?p=13273"),
    });

    private static Dictionary<uint, DumpCode> Exceptions => ExceptionsTable.Value;

    public static IEnumerable<KeyValuePair<uint, DumpCode>> All => BugChecks.Concat(Exceptions);

    public static DumpCode? Find(DumpKind kind, uint code) => (kind == DumpKind.System ? BugChecks : Exceptions).GetValueOrDefault(code);

    private static DumpCode Bug(string name, string meaning, string check, string page, int address = 0) => new(name, meaning, check, Pages + page, address);

    private static DumpCode Status(string name, string meaning, string check) => new(name, meaning, check, StatusPage);
}
