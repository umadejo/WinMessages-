using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WinMessages.Core.Tests;

/// <summary>El programa puede ejecutarse como administrador: revisa el código para que siga siendo de solo lectura.</summary>
public class ReadOnlyTests
{
    // Excepciones aprobadas por el usuario: abrir CBS y DISM, los volcados de memoria, los idiomas, los perfiles de energía y las copias del programa que se comprueban, solo para leer.
    private const string AllowedRead =
        "using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);";

    // Única excepción aprobada por el usuario: abrir el navegador con una página web, cuando pulsa el enlace.
    private const string AllowedBrowser =
        "using var process = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });";

    // Única pantalla de Windows que se abre, aprobada por el usuario: la de Windows Update, cuando pulsa su botón.
    private const string AllowedSettings =
        "using var process = Process.Start(new ProcessStartInfo(\"ms-settings:windowsupdate\") { UseShellExecute = true });";

    // Abrir el Explorador en lo que ocupa el disco, aprobado por el usuario, cuando pulsa su botón. Solo lo marca: no lo abre.
    private const string AllowedExplorer =
        "using var process = Process.Start(new ProcessStartInfo(explorer, $\"/select,\\\"{path}\\\"\") { UseShellExecute = false });";

    // Abrir en el Explorador la carpeta de los registros, aprobado por el usuario, cuando pulsa su botón. Nunca un archivo.
    private const string AllowedFolder =
        "using var process = Process.Start(new ProcessStartInfo(explorer, $\"\\\"{path}\\\"\") { UseShellExecute = false });";

    // Preguntar cuánto espacio queda en una carpeta de la red, aprobado por el usuario como parte de su prueba.
    private const string AllowedSpaceImport = "[DllImport(\"kernel32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]";

    // Limita de dónde se cargan las bibliotecas. No cambia nada fuera del programa.
    private const string AllowedProtection = "[DllImport(\"kernel32.dll\", ExactSpelling = true)]";

    // La función de Windows que hace falta para borrar una carpeta como lo hace el Explorador, aprobado por el usuario.
    private const string AllowedShellImport = "[DllImport(\"shell32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]";

    // Única excepción aprobada por el usuario: leer la configuración y los contadores de red.
    private const string AllowedNetworkInfo = "using System.Net.NetworkInformation;";

    // Única excepción aprobada por el usuario: las dos funciones de Windows que dicen qué programa usa cada puerto.
    private const string AllowedImport = "[DllImport(\"iphlpapi.dll\", ExactSpelling = true)]";

    // Preguntar la temperatura a las gráficas y a los discos, aprobado por el usuario.
    private static readonly string[] AllowedTemperatureImports =
    [
        "[DllImport(\"gdi32.dll\", ExactSpelling = true)]",
        "[DllImport(\"kernel32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]",
        "[DllImport(\"kernel32.dll\", ExactSpelling = true)]",
    ];

    // Contar los bytes de cada proceso con el seguimiento de Windows, en la copia auxiliar, aprobado por el usuario.
    private static readonly string[] AllowedTraceImports =
    [
        "[DllImport(\"advapi32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]",
        "[DllImport(\"advapi32.dll\", ExactSpelling = true)]",
    ];

    // Pedir la lista de procesos con sus contadores, solo para leer, aprobado por el usuario.
    private const string AllowedProcessListImport = "[DllImport(\"ntdll.dll\", ExactSpelling = true)]";

    // Leer los planes de energía, aprobado por el usuario.
    private const string AllowedPowerImport = "[DllImport(\"powrprof.dll\", ExactSpelling = true)]";

    // Leer los nombres de los archivos abiertos, en las copias auxiliares, aprobado por el usuario.
    private static readonly string[] AllowedNameImports =
    [
        "[DllImport(\"kernel32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]",
        "[DllImport(\"advapi32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]",
        "[DllImport(\"advapi32.dll\", ExactSpelling = true)]",
    ];

    // Poner un tope al programa que elige el usuario, aprobado por él.
    private static readonly string[] AllowedQuotaImports =
    [
        "[DllImport(\"kernel32.dll\", ExactSpelling = true, SetLastError = true)]",
        "[DllImport(\"kernel32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]",
    ];

    // Mirar los procesos terminados que Windows conserva y los que no responden, solo para leer, aprobado por el usuario.
    private static readonly string[] AllowedStateImports =
    [
        "[DllImport(\"kernel32.dll\", ExactSpelling = true, SetLastError = true)]",
        "[DllImport(\"kernel32.dll\", ExactSpelling = true)]",
        "[DllImport(\"kernel32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]",
        "[DllImport(\"ntdll.dll\", ExactSpelling = true)]",
        "[DllImport(\"user32.dll\", ExactSpelling = true)]",
    ];

    // Preguntar al usuario desde la copia elevada, antes de añadir una excepción a Microsoft Defender.
    private const string AllowedQuestionImport = "[DllImport(\"user32.dll\", CharSet = CharSet.Unicode, ExactSpelling = true)]";

    private const string NetworkTypes = @"HttpClient|WebClient|WebRequest|Socket|TcpClient|UdpClient|System\.Net\b";

    // Único archivo que envía las pruebas de red, aprobado por el usuario. HTTP tampoco se permite ahí.
    private const string ProbeFile = "NetworkProbe.cs";

    [Theory]
    // Cambiar, vaciar o copiar registros, o escribir en ellos: en ningún sitio.
    [InlineData(@"ClearLog|\.Clear\(|SaveChanges|ExportLog|EventLogConfiguration|EvtClearLog", null)]
    [InlineData(@"WriteEntry|WriteEvent|CreateEventSource|DeleteEventSource|new EventLog\(|EventLog\.", null)]
    [InlineData(@"\bRegistry\b|RegistryKey|ServiceController", null)]
    // Escribir o borrar archivos: solo al exportar.
    [InlineData(@"\bFile\.(Delete|Move|Copy|Write|Append|Create|Open|Replace|Set)|FileStream|Directory\.(Delete|Move|Create)|FileInfo|DirectoryInfo", "ExportFile.cs")]
    // Borrar carpetas del usuario: en un único archivo, aprobado por él. Vaciar la Papelera: en ningún sitio.
    [InlineData(@"FileOperation|FileIO|3ad05575", "FolderRemover.cs")]
    [InlineData(@"SHEmptyRecycleBin|SHFileOperation|RemoveDirectory|DeleteFile", null)]
    // Tareas programadas: solo la del registro de recursos, en un único archivo, aprobado por el usuario.
    [InlineData(@"(?i)Schedule\.Service|schtasks|ScheduledTask|TaskDefinition|DeleteTask|CreateFolder", "RecorderTask.cs")]
    // Abrir otros programas: solo para pedir permisos, además de la excepción del navegador.
    [InlineData(@"Process\.Start|ProcessStartInfo", "Elevation.cs")]
    // Sacar archivos de un ZIP, que es texto ajeno, o firmar: en ningún sitio. La firma se hace fuera del programa.
    [InlineData(@"ExtractTo|ZipFile\b|ZipArchiveMode\.(Create|Update)", null)]
    [InlineData(@"SignData|SignHash|CngKey|ImportPkcs8|ImportECPrivateKey|ExportECPrivateKey", null)]
    // Conexiones de red: solo para consultar a los foros y si hay una versión nueva, aprobado por el usuario.
    [InlineData(NetworkTypes, "ServiceClient.cs")]
    // Páginas web dentro del programa, que ejecutarían código ajeno: en ningún sitio, por decisión del usuario.
    [InlineData(@"WebView|WebBrowser|HtmlDocument|XamlReader|Assembly\.Load|JavaScript", null)]
    // WMI: solo para consultar la red y los dispositivos, en un único archivo, aprobado por el usuario, y sin llamar a métodos ni guardar cambios. Aparte, y también aprobados, Defender y los ahorros de las tarjetas de red.
    [InlineData(@"System\.Management|Management(Object|Class|Scope|Base|Path)", "WmiReader.cs")]
    [InlineData(@"InvokeMethod|\.Put\(|\.Delete\(\)|ManagementClass", null)]
    // Microsoft Defender: en un único archivo, aprobado por el usuario, y solo sus excepciones. Apagarlo o cambiar otro ajuste: en ningún sitio.
    [InlineData(@"MSFT_Mp|Windows\Defender", "DefenderStore.cs")]
    [InlineData(@"(?i)MpPreference -|MpCmdRun|DisableRealtime|DisableBehavior|DisableIOAV|DisableScript|TamperProtection|ThreatIDDefault|MAPSReporting|SubmitSamples|EnableControlledFolder|AttackSurface", null)]
    // Cortafuegos: en un único archivo, aprobado por el usuario. Ni netsh ni PowerShell, ni borrar todas las reglas.
    [InlineData(@"HNetCfg|FwPolicy|FirewallEnabled", "FirewallStore.cs")]
    [InlineData(@"(?i)netsh|advfirewall|NetFirewall|powershell\.exe|cmd\.exe|RestoreLocalFirewallDefaults|BlockAllInboundTraffic|DefaultInboundAction", null)]
    // Windows Update: solo leer su última búsqueda, en un único archivo, aprobado por el usuario. Descargar, instalar u ocultar: en ningún sitio.
    [InlineData(@"Microsoft\.Update|GetTypeFrom(ProgID|CLSID)|CreateInstance|\bdynamic\b", "UpdateReader.cs")]
    [InlineData(@"(?i)Update(Installer|Downloader|ServiceManager)|DetectNow|\.(Begin)?(Download|Install)\(|AcceptEula|\.IsHidden\s*=[^=]|usoclient|pnputil|\.Online\s*=\s*true", null)]
    // Uso de la red por programa: solo leerlo, en un único archivo, aprobado por el usuario.
    [InlineData(@"Windows\.Networking|ConnectionProfile|NetworkUsage\w*Async", "UsageReader.cs")]
    // Las demás funciones modernas de Windows: en ningún sitio.
    [InlineData(@"using Windows\.(?!Networking\.Connectivity;)|CreateConnectionProfile|AcquireConnection|ConnectivityManager", null)]
    // Enviar pings: solo en las pruebas de red y al buscar dispositivos, aprobado por el usuario. Escuchar conexiones: en ningún sitio.
    [InlineData(@"new Ping\(|SendPing", ProbeFile)]
    [InlineData(@"TcpListener|HttpListener|\.Listen\(|\.Accept(Async)?\(|\.Bind\(", null)]
    // Seguimientos de Windows: solo para las copias auxiliares, en dos archivos.
    [InlineData(@"\w+Trace(W|Ex2?)?\(|TraceEventSession|EventListener|logman|pktmon|(?i)\bpcap", "TraceSession.cs")]
    // Cambiar los planes de energía: en un único archivo, aprobado por el usuario. Suspender, impedirlo o usar powercfg: en ningún sitio.
    [InlineData(@"\bPower(Set(?!ting\()|Write(?!r\()|Create|Delete|Duplicate|Import|Replace|Restore|Remove|Register)\w*\(", "PowerWriter.cs")]
    [InlineData(@"(?i)powercfg|CallNtPowerInformation|SetSuspendState|SetThreadExecutionState|Win32_PowerPlan", null)]
    // Limitar otros programas: en un único archivo, aprobado por el usuario. Cerrarlos, pararlos o cambiar su prioridad: en ningún sitio.
    [InlineData(@"JobObject|OpenProcess\(", "QuotaJobs.cs")]
    // Abrir un hilo o copiar una referencia de otro programa: solo para saber a qué proceso apunta, en un único archivo, aprobado por el usuario.
    [InlineData(@"DuplicateHandle|OpenThread\(|EnumWindows|SendMessage|PostMessage", "ProcessStateReader.cs")]
    // Mirar qué ventana está delante, sin su título ni su contenido: en un único archivo, aprobado por el usuario. Vigilar el teclado, el ratón o la pantalla: en ningún sitio.
    [InlineData(@"GetForegroundWindow", "ForegroundReader.cs")]
    [InlineData(@"GetWindowText|SetWindowsHook|GetAsyncKeyState|GetKeyboardState|SetForegroundWindow|BitBlt|PrintWindow|CopyFromScreen", null)]
    [InlineData(@"TerminateProcess|TerminateJob|\.Kill\(|CloseMainWindow|(Nt|Zw)?Suspend(Process|Thread)|PriorityClass|ProcessorAffinity|MinWorkingSet|MaxWorkingSet|(Write|Create)(Process|Remote)\w*\(", null)]
    [InlineData(@"HttpClient|WebClient|WebRequest", "ServiceClient.cs")]
    [InlineData(@"DllImport\(|LibraryImport", "FinalPath.cs")]
    public void Source_HasNoForbiddenCalls(string pattern, string? allowedFile)
    {
        var files = Directory.GetFiles(FindSourceFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !Regex.IsMatch(path, @"[\\/](obj|bin)[\\/]"))
            .ToList();
        Assert.NotEmpty(files);

        var offenders = files
            .Where(path => Path.GetFileName(path) != allowedFile)
            .SelectMany(path => File.ReadLines(path).Select((line, index) => (path, line, index)))
            .Where(item => !item.line.TrimStart().StartsWith("//", StringComparison.Ordinal) && Regex.IsMatch(item.line, pattern)
                && !(Path.GetFileName(item.path) is "TextLogSource.cs" or "DumpReader.cs" or "LanguageFiles.cs" or "ProfileFiles.cs" or "IntegrityChecker.cs" && item.line.Trim() == AllowedRead)
                && !(Path.GetFileName(item.path) == "Browser.cs" && item.line.Trim() is AllowedBrowser or AllowedSettings or AllowedExplorer or AllowedFolder)
                && !(Path.GetFileName(item.path) == "FolderSpace.cs" && item.line.Trim() == AllowedSpaceImport)
                && !(Path.GetFileName(item.path) is ("FirewallStore.cs" or "RecorderTask.cs") && pattern.StartsWith("Microsoft", StringComparison.Ordinal))
                && !(Path.GetFileName(item.path) is "HistoryStore.cs" or "JournalStore.cs" or "PowerStore.cs" or "AdapterNotes.cs" or "QuotaStore.cs" && pattern.Contains("FileStream", StringComparison.Ordinal))
                && !(Path.GetFileName(item.path) == ProbeFile && pattern == NetworkTypes)
                && !(Path.GetFileName(item.path) == "NetworkReader.cs" && item.line.Trim() == AllowedNetworkInfo)
                && !(Path.GetFileName(item.path) == "FolderRemover.cs" && item.line.Trim() == AllowedShellImport)
                && !(Path.GetFileName(item.path) == "NativeLibraries.cs" && item.line.Trim() == AllowedProtection)
                && !(Path.GetFileName(item.path) == "TemperatureReader.cs" && AllowedTemperatureImports.Contains(item.line.Trim()))
                && !(Path.GetFileName(item.path) == "TraceSession.cs" && AllowedTraceImports.Contains(item.line.Trim()))
                && !(Path.GetFileName(item.path) == "ConnectionReader.cs" && item.line.Trim() == AllowedImport)
                && !(Path.GetFileName(item.path) == "CacheTrace.cs" && item.line.Trim() == AllowedProcessListImport)
                && !(Path.GetFileName(item.path) == "OpenFileNames.cs" && (AllowedNameImports.Contains(item.line.Trim()) || pattern.StartsWith(@"\w+Trace(", StringComparison.Ordinal)))
                && !(Path.GetFileName(item.path) == "DefenderStore.cs" && (item.line.Trim() == AllowedQuestionImport || pattern.StartsWith("System", StringComparison.Ordinal) || pattern.StartsWith("InvokeMethod", StringComparison.Ordinal)))
                && !(Path.GetFileName(item.path) == "AdapterStore.cs" && (pattern.StartsWith("System", StringComparison.Ordinal) || pattern.StartsWith("InvokeMethod", StringComparison.Ordinal)))
                && !(Path.GetFileName(item.path) is "PowerReader.cs" or "PowerWriter.cs" && item.line.Trim() == AllowedPowerImport)
                && !(Path.GetFileName(item.path) == "QuotaJobs.cs" && AllowedQuotaImports.Contains(item.line.Trim()))
                && !(Path.GetFileName(item.path) == "ProcessStateReader.cs" && (AllowedStateImports.Contains(item.line.Trim()) || (pattern.StartsWith("JobObject", StringComparison.Ordinal) && !item.line.Contains("JobObject"))))
                && !(Path.GetFileName(item.path) == "ForegroundReader.cs" && item.line.Trim() == "[DllImport(\"user32.dll\", ExactSpelling = true)]")
                && !(Path.GetFileName(item.path) == "PagingReader.cs" && item.line.Trim() == AllowedProcessListImport))
            .Select(item => $"{Path.GetFileName(item.path)}:{item.index + 1}: {item.line.Trim()}");

        Assert.Empty(offenders);
    }

    [Fact]
    public void ConnectionReader_OnlyImportsTheTwoApprovedFunctions()
    {
        // La misma biblioteca tiene funciones que cierran conexiones o cambian la red.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "ConnectionReader.cs"));
        Assert.Equal(["GetExtendedTcpTable", "GetExtendedUdpTable"], Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);
        Assert.DoesNotMatch(@"NativeLibrary|GetDelegateForFunctionPointer|\bProcess\.|\.Kill", code);
    }

    [Fact]
    public void PowerReader_OnlyReadsThePlans()
    {
        // La misma biblioteca tiene funciones que cambian, activan y borran planes.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "PowerReader.cs"));
        Assert.Equal(
            ["PowerGetActiveScheme", "PowerEnumerate", "PowerReadFriendlyName", "PowerReadACValueIndex", "PowerReadDCValueIndex"],
            Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);
        Assert.DoesNotMatch(@"NativeLibrary|GetDelegateForFunctionPointer|\bProcess\b", code);
    }

    [Fact]
    public void PowerWriter_OnlyHasTheApprovedChanges()
    {
        // Aprobado por el usuario: crear, cambiar, activar y borrar solo el plan de WinMessages, y volver al suyo.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "PowerWriter.cs"));
        Assert.Equal(
            ["PowerDuplicateScheme", "PowerWriteFriendlyName", "PowerWriteACValueIndex", "PowerSetActiveScheme", "PowerDeleteScheme"],
            Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);

        // Solo PowerStore pide cambios. Cambia y renombra lo que acaba de crear, y borra eso o lo que tiene anotado como propio.
        var store = File.ReadAllText(Path.Combine(folder, "PowerStore.cs"));
        Assert.Equal(
            ["Activate(created)", "Activate(plan)", "Activate(plan)", "Delete(created)", "Delete(plan)", "Duplicate(source)", "Rename(created", "Write(created"],
            Regex.Matches(store, @"writer\.(\w+\(\w+\)?)").Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal));
        Assert.Equal(["Apply", "Return", "Remove"], Regex.Matches(store, @"public void (\w+)\([^{]*\)\s*\{\s*ThrowIfElevated\(\);").Select(match => match.Groups[1].Value));
        Assert.Equal(3, Regex.Count(store, @"public void \w+\("));
        Assert.Equal(["ExportFile.WriteLines(MemoryPath"], Regex.Matches(store, @"ExportFile\.Write\w*\(\w*").Select(match => match.Value));
        Assert.DoesNotMatch(@"Directory\.(Delete|Move)|FileStream|\bFile\.(Delete|Move|Copy|Write|Append|Create|Open|Replace|Set)", store);
        Assert.Equal(["MainViewModel.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("new PowerWriter(")).Select(Path.GetFileName));
    }

    [Fact]
    public void PagingReader_OnlyAsksForTheProcessList()
    {
        // La misma función contesta a muchas otras preguntas, y la misma biblioteca puede cambiar procesos.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "PagingReader.cs"));
        Assert.Equal(["NtQuerySystemInformation"], Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.Contains("const int ProcessList = 5;", code);
        Assert.Equal(["ProcessList", "int kind"], Regex.Matches(code, @"NtQuerySystemInformation\(([\w ]+),").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);
        Assert.DoesNotMatch(@"NativeLibrary|GetDelegateForFunctionPointer|\.Kill|GetProcessById|GetProcesses|OpenProcess", code);
        Assert.Equal(["Process.GetCurrentProcess"], Regex.Matches(code, @"\bProcess\.\w+").Select(match => match.Value));
    }

    [Fact]
    public void ProcessStateReader_OnlyLooks()
    {
        // Con las mismas funciones se podría parar un programa, leer su memoria o cerrarle una referencia, que lo haría fallar.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "ProcessStateReader.cs"));
        Assert.Equal(
            ["OpenProcess", "OpenThread", "GetCurrentThreadId", "GetCurrentProcess", "GetProcessTimes", "GetExitCodeProcess", "K32GetProcessImageFileNameW", "GetProcessId", "GetProcessIdOfThread", "DuplicateHandle", "CloseHandle",
                "NtQuerySystemInformation", "EnumWindows", "IsWindowVisible", "IsHungAppWindow", "GetWindowThreadProcessId"],
            Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);
        Assert.DoesNotMatch(@"NativeLibrary|GetDelegateForFunctionPointer", code);

        // Los permisos justos: preguntar datos básicos, y copiar una referencia.
        Assert.Contains("const uint Look = 0x1000;", code);
        Assert.Contains("const uint LookThread = 0x0800;", code);
        Assert.Contains("const uint Copy = 0x0040;", code);
        Assert.Equal(["Look", "Copy", "Look", "Look", "uint access"], Regex.Matches(code, @"OpenProcess\(([\w ]+),").Select(match => match.Groups[1].Value));
        Assert.Equal(["LookThread", "uint access"], Regex.Matches(code, @"OpenThread\(([\w ]+),").Select(match => match.Groups[1].Value));

        // La copia se hace aquí, solo con el permiso de mirar de su tipo y sin cerrar la original.
        Assert.Contains("DuplicateHandle(owner, (nint)reference.Handle, GetCurrentProcess(), out var copy, isProcess ? Look : LookThread, false, 0)", code);
        Assert.Equal(2, Regex.Count(code, @"DuplicateHandle\("));
        Assert.Contains("const int ReferenceQuestion = 64;", code);
        Assert.Equal(["ReferenceQuestion", "int kind"], Regex.Matches(code, @"NtQuerySystemInformation\(([\w ]+),").Select(match => match.Groups[1].Value));

        // Como administrador llegaría a programas que no son del usuario.
        Assert.Matches(@"FindHolders\(HashSet<int> ended, [^)]*\)\s*\{\s*if \(Environment\.IsPrivilegedProcess\)\s*\{\s*return null;", code);
    }

    [Fact]
    public void ForegroundReader_OnlyAsksWhoseWindowIsInFront()
    {
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "ForegroundReader.cs"));
        Assert.Equal(["GetForegroundWindow", "GetWindowThreadProcessId"], Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);
        Assert.Contains("ShowActivated=\"False\"", File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "NoticeWindow.xaml")));
    }

    [Fact]
    public void QuotaJobs_OnlyLimitsProcessorMemoryAndUpload()
    {
        // Con las mismas funciones se podría cerrar un programa, impedirle abrir otros o leer su memoria.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "QuotaJobs.cs"));
        Assert.Equal(
            ["OpenProcess", "GetProcessTimes", "QueryFullProcessImageNameW", "CreateJobObjectW", "AssignProcessToJobObject", "SetInformationJobObject", "SetInformationJobObject", "SetInformationJobObject", "CloseHandle"],
            Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);

        // Los permisos justos, y solo el tope de memoria y dejar fuera lo que abra. Cerrar el programa al soltar el grupo sería 0x2000.
        Assert.Contains("const uint Access = 0x0100 | 0x0001 | 0x1000;", code);
        Assert.Equal(["Access", "Access", "uint access"], Regex.Matches(code, @"OpenProcess\(([\w ]+),").Select(match => match.Groups[1].Value));
        Assert.Contains("const uint MemoryLimit = 0x0200;", code);
        Assert.Contains("const uint ChildrenStayOut = 0x1000;", code);
        Assert.Equal(["Flags = ChildrenStayOut | (memory is null ? 0 : MemoryLimit), JobMemory", "Flags = cpu is null ? 0 : HardCap, Rate", "Flags = upload is null ? 0 : NetworkCap, Bytes"], Regex.Matches(code, @"Flags = .*?, \w+(?= = )").Select(match => match.Value));
        Assert.Contains("const uint NetworkCap = 0x1 | 0x2;", code);
        Assert.Equal(["BasicKind", "CpuKind", "NetworkKind"], Regex.Matches(code, @"SetInformationJobObject\(job, (\w+)").Select(match => match.Groups[1].Value));

        // Nunca como administrador, y solo el mismo proceso que se eligió.
        Assert.Equal(["Create", "Add", "Limit"], Regex.Matches(code, @"public \w+ (\w+)\([^)]*\)\s*\{\s*ThrowIfElevated\(\);").Select(match => match.Groups[1].Value));
        Assert.Contains("GetPath(handle, process.Start) == process.Path && AssignProcessToJobObject(job, handle)", code);
        Assert.Contains("&& QuotaGuard.Allows(text.ToString(), windows, own)", code);
        Assert.Equal(1, Regex.Count(code, @"&& AssignProcessToJobObject\("));

        // La ventana pregunta antes de poner la primera, y también antes de guardarla. La copia en segundo plano solo pone las guardadas.
        var panel = File.ReadAllText(Path.Combine(folder, "QuotaPanel.cs"));
        Assert.InRange(panel.IndexOf("if (!Confirm(", StringComparison.Ordinal), 0, panel.IndexOf("new ActiveQuota(", StringComparison.Ordinal));
        Assert.InRange(panel.IndexOf("if (!Confirm(", StringComparison.Ordinal), 0, panel.IndexOf("[target.Path] = quota }", StringComparison.Ordinal));
        Assert.Equal(["QuotaKeeper.cs", "QuotaPanel.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("new ActiveQuota(")).Select(Path.GetFileName).Order());
        Assert.Contains("foreach (var (path, quota) in quotas)", File.ReadAllText(Path.Combine(folder, "QuotaKeeper.cs")));
    }

    [Fact]
    public void OpenFileNames_OnlyListensForAMoment()
    {
        // Con las mismas funciones se podrían parar los seguimientos de otros programas o guardar uno en un archivo.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "OpenFileNames.cs"));
        Assert.Equal(
            ["QueryDosDeviceW", "StartTraceW", "ControlTraceW", "OpenTraceW", "ProcessTrace", "CloseTrace"],
            Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotMatch("EntryPoint|NativeLibrary|GetDelegateForFunctionPointer", code);
        Assert.Contains("const string Session = \"WinMessages-Cache\";", code);
        Assert.Equal(["_, Session", "_, Session"], Regex.Matches(code, @"= StartTraceW\(out ([\w ]+, \w+)").Select(match => match.Groups[1].Value));
        Assert.Equal(["0, Session"], Regex.Matches(code, @"= ControlTraceW\((\w+, \w+)").Select(match => match.Groups[1].Value));
        Assert.Contains("Write(64, 0x02000100);", code);
        Assert.DoesNotMatch(@"Write\((108|112)", code);

        Assert.Equal(["CacheTrace.cs", "FileTrace.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("OpenFileNames.")).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void FileTrace_OnlyCountsBytesForItsOwnWindow()
    {
        // Solo los nombres y las escrituras: con otras palabras clave llegarían las lecturas y todo lo que se hace con los archivos.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "FileTrace.cs"));
        Assert.Matches(@"public static int Run\([^)]*\)\s*\{\s*if \(!Environment\.IsPrivilegedProcess\)\s*\{\s*return TrafficResult\.NotElevated;", code);
        Assert.Equal(1, Regex.Count(code, "public static") - 1);
        Assert.Contains("const ulong NamesAndWrites = 0x210;", code);
        Assert.Equal(["edd08927-9cc4-4e65-b970-c2560fb5c289"], Regex.Matches(code, "[0-9a-f]{8}-([0-9a-f]{4}-){3}[0-9a-f]{12}").Select(match => match.Value));
        Assert.Equal(["Session, Provider, NamesAndWrites"], Regex.Matches(code, @"new TraceSession\(([^)]*)\)").Select(match => match.Groups[1].Value));

        // Ni abre archivos ni escribe fuera del canal de su ventana, que no puede usar sus permisos.
        Assert.DoesNotMatch(@"\bextern\b|\bFile\.\w|FileStream|Directory\.|StreamReader", code);
        Assert.Contains("PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification", code);
        Assert.Equal(1, Regex.Count(code, @"new StreamWriter\(pipe\)"));
        Assert.Equal(["Program.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("FileTrace.Run")).Select(Path.GetFileName));
    }

    [Fact]
    public void CacheTrace_OnlyReadsWhoUsesTheCache()

    {
        // Con las mismas bibliotecas se podría vaciar la caché, cambiar procesos o guardar un seguimiento.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "CacheTrace.cs"));
        Assert.Equal(
            ["NtQuerySystemInformation", "RtlAdjustPrivilege"],
            Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);
        Assert.DoesNotMatch("NtSetSystemInformation|NativeLibrary|GetDelegateForFunctionPointer|OpenProcess", code);
        Assert.Matches(@"public static int Run\([^)]*\)\s*\{\s*if \(!Environment\.IsPrivilegedProcess\)\s*\{\s*return CacheResult\.NotElevated;", code);
        Assert.Equal(1, Regex.Count(code, @"public static \w+ \w+\("));

        // Solo estas preguntas, y un solo permiso.
        Assert.Equal(["SuperfetchQuestion = 79", "MemoryListQuestion = 80", "PagesQuestion = 6", "RangesQuestion = 17"], Regex.Matches(code, @"const int (\w+Question = \d+);").Select(match => match.Groups[1].Value));
        Assert.Equal(["MemoryListQuestion", "SuperfetchQuestion", "int kind"], Regex.Matches(code, @"NtQuerySystemInformation\(([\w ]+),").Select(match => match.Groups[1].Value));
        Assert.Equal(["PagesQuestion", "RangesQuestion", "int question"], Regex.Matches(code, @"AskSuperfetch\(([\w ]+),").Select(match => match.Groups[1].Value));
        Assert.Contains("ProfilePrivilege = 13;", code);
        Assert.Equal(["ProfilePrivilege", "int privilege"], Regex.Matches(code, @"RtlAdjustPrivilege\(([\w ]+),").Select(match => match.Groups[1].Value));

        // Solo escribe en el canal de su ventana, que no puede usar sus permisos.
        Assert.Contains("PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification", code);
        Assert.Equal(1, Regex.Count(code, @"new StreamWriter\(pipe\)"));
        Assert.Equal(["Program.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("CacheTrace.Run")).Select(Path.GetFileName));
    }

    [Fact]
    public void NetworkTrace_OnlyCountsBytesForItsOwnWindow()
    {
        // Con las mismas funciones se podrían parar los seguimientos de otros programas o de Windows, o guardar el tráfico en un archivo.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "NetworkTrace.cs"));
        var session = File.ReadAllText(Path.Combine(folder, "TraceSession.cs"));
        Assert.Equal(
            ["StartTraceW", "ControlTraceW", "EnableTraceEx2", "OpenTraceW", "ProcessTrace", "CloseTrace"],
            Regex.Matches(session, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", session);
        Assert.DoesNotMatch(@"\bextern\b", code);
        Assert.Matches(@"public static int Run\([^)]*\)\s*\{\s*if \(!Environment\.IsPrivilegedProcess\)\s*\{\s*return TrafficResult\.NotElevated;", code);
        Assert.Equal(1, Regex.Count(code, "public static int"));

        // Un solo seguimiento, con su nombre, y un solo proveedor.
        Assert.Contains("const string Session = \"WinMessages-Red\";", code);
        Assert.Equal(["out handle, session", "out var handle, session"], Regex.Matches(session, @"= StartTraceW\((out [\w ]+, \w+)").Select(match => match.Groups[1].Value).Order());
        Assert.Equal(["0, session"], Regex.Matches(session, @"= ControlTraceW\((\w+, \w+)").Select(match => match.Groups[1].Value));
        Assert.Contains("Write(64, 0x100);", session);
        Assert.DoesNotMatch(@"Write\((108|112)", session);
        Assert.Equal(["7dd42a49-5329-4832-8dfd-43d979153a88"], Regex.Matches(code, "[0-9a-f]{8}-([0-9a-f]{4}-){3}[0-9a-f]{12}").Select(match => match.Value));
        Assert.Equal(1, Regex.Count(session, @"Check\(EnableTraceEx2\(handle, provider,"));
        Assert.Equal(["Session, Provider, Ipv4AndIpv6"], Regex.Matches(code, @"new TraceSession\(([^)]*)\)").Select(match => match.Groups[1].Value));

        // Solo escribe en el canal de su ventana, que no puede usar sus permisos.
        Assert.Contains("PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification", code);
        Assert.Equal(1, Regex.Count(code, @"new StreamWriter\(pipe\)"));

        var files = Directory.GetFiles(FindSourceFolder(), "*.cs", SearchOption.AllDirectories).Where(path => !Regex.IsMatch(path, @"[\\/](obj|bin)[\\/]")).ToList();
        Assert.Equal(["CacheTrace.cs", "DefenderStore.cs", "FileTrace.cs", "HelperPipe.cs", "NetworkTrace.cs"], Named("NamedPipe"));
        Assert.Equal(["FileTrace.cs", "NetworkTrace.cs"], Named("new TraceSession("));
        Assert.Equal(["Program.cs"], Named("NetworkTrace.Run"));

        IEnumerable<string?> Named(string text) => files.Where(path => File.ReadAllText(path).Contains(text)).Select(Path.GetFileName).Order();
    }

    [Fact]
    public void TemperatureReader_OnlyAsksForTheTemperature()
    {
        // Con las mismas funciones se podría escribir en un disco o cambiar la gráfica: solo se admiten estas preguntas y sin ningún permiso.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "TemperatureReader.cs"));
        Assert.Equal(
            ["D3DKMTEnumAdapters2", "D3DKMTQueryAdapterInfo", "D3DKMTCloseAdapter", "CreateFileW", "DeviceIoControl"],
            Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("EntryPoint", code);
        Assert.Contains("const uint NoAccess = 0;", code);
        Assert.Equal(1, Regex.Count(code, @"= CreateFileW\("));
        Assert.Contains("CreateFileW($@\"\\\\.\\PhysicalDrive{index}\", NoAccess, ShareAll, 0, OpenExisting, 0, 0);", code);
        Assert.Equal(["0x2D1400"], Regex.Matches(code, "0x[0-9A-Fa-f]+").Select(match => match.Value));
        Assert.Equal(1, Regex.Count(code, @"&& DeviceIoControl\(disk, AskProperty,"));
        Assert.Equal(2, Regex.Count(code, @"DeviceIoControl\("));
        Assert.Equal(["8", "62", "63"], Regex.Matches(code, @"Question = (\d+);").Select(match => match.Groups[1].Value));
        Assert.Equal(["LimitsQuestion", "NamesQuestion", "PerformanceQuestion"], Regex.Matches(code, @"\bAsk\(\w+, (\w+Question)").Select(match => match.Groups[1].Value).Order());
    }

    [Fact]
    public void UpdateReader_OnlyReadsTheLastSearch()
    {
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "UpdateReader.cs"));
        Assert.Equal(
            ["Microsoft.Update.Searcher", "Microsoft.Update.SystemInfo", "Microsoft.Update.AutoUpdate"],
            Regex.Matches(code, "Create\\(\"([^\"]+)\"").Select(match => match.Groups[1].Value));

        // Un solo sitio crea el buscador, siempre sin conexión, y solo hace estas tres preguntas.
        Assert.Matches("dynamic searcher = Create\\(\"Microsoft\\.Update\\.Searcher\"\\);\\s+searcher\\.Online = false;\\s+return searcher;", code);
        Assert.Equal(["PendingDrivers", "PendingSystem", "InstalledSystem"], Regex.Matches(code, @"CreateSearcher\(\)\.Search\((\w+)\)").Select(match => match.Groups[1].Value));
        Assert.Equal(3, Regex.Count(code, @"\.(Begin)?Search\("));
        Assert.Single(Regex.Matches(code, @"\.QueryHistory\("));
    }

    [Fact]
    public void NewVersions_AreOnlyAskedForWithTheButton()
    {
        // Aprobado por el usuario: una sola dirección, al pulsar el botón, sin descargar nada y nunca como administrador ni desde la consola.
        var app = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var service = File.ReadAllText(Path.Combine(app, "ServiceClient.cs"));
        Assert.Equal(2, Regex.Count(service, @"\bReadAsync\((address|new Uri\(ReleaseCheck\.Service\)), cancellation\)"));
        Assert.Single(Regex.Matches(service, @"SendAsync\("));
        Assert.Contains("Environment.IsPrivilegedProcess", service);

        IEnumerable<string?> Users(string pattern) => Directory.GetFiles(FindSourceFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !Regex.IsMatch(path, @"[\\/](obj|bin)[\\/]") && Regex.IsMatch(File.ReadAllText(path), pattern)).Select(Path.GetFileName).Order();
        Assert.Equal(["ReleasePanel.cs"], Users(@"\.ReadLatestAsync\("));
        Assert.Equal(["MainWindow.xaml.cs"], Users(@"new ReleaseWindow\("));
        Assert.Single(Regex.Matches(File.ReadAllText(Path.Combine(app, "MainWindow.xaml.cs")), @"new ReleaseWindow\("));
        Assert.Equal(["ReleaseCheck.cs"], Users(@"github\.com"));
    }

    [Fact]
    public void LanSearch_CannotLeaveTheLocalNetwork()
    {
        // El usuario aprobó un ping por dirección solo dentro de su red: un único salto lo garantiza.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "NetworkProbe.cs"));
        var ask = Regex.Match(code, @"Task<bool> AskAsync.*?\n    \}", RegexOptions.Singleline).Value;
        Assert.Single(Regex.Matches(ask, "SendPingAsync"));
        Assert.Contains("new PingOptions(1, true)", ask);
        Assert.Contains("ThrowIfElevated();", ask);
    }

    [Fact]
    public void Pings_AreOnlySentByTheThreeApprovedCallers()
    {
        // Un paquete por segundo sin el límite de 20: aprobado por el usuario solo para la medida de latencia.
        var callers = Directory.GetFiles(FindSourceFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !Regex.IsMatch(path, @"[\\/](obj|bin)[\\/]") && Regex.IsMatch(File.ReadAllText(path), @"\.(PingAsync|SendHopAsync)\("))
            .Select(Path.GetFileName);
        Assert.Equal(["LatencyMonitor.cs", "ProbePanel.cs", "ProbeRunner.cs"], callers.Order());
        Assert.Equal((3, TimeSpan.FromHours(3)), (LatencyMonitor.MaxTargets, LatencyMonitor.MaxDuration));
    }

    [Fact]
    public void FirewallStore_OnlyMakesTheApprovedChanges()
    {
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "FirewallStore.cs"));
        Assert.Equal(["PolicyClass", "RuleClass", "string id"], Regex.Matches(code, "Create\\(([^)]+)\\)").Select(match => match.Groups[1].Value).Distinct());
        Assert.Equal(2, Regex.Count(code, "[0-9A-F]{8}-([0-9A-F]{4}-){3}[0-9A-F]{12}"));

        // Una sola forma de añadir, quitar, activar y encender, y siempre después de comprobar los permisos.
        Assert.Single(Regex.Matches(code, @"\.Rules\.Add\("));
        Assert.Single(Regex.Matches(code, @"\.Rules\.Remove\("));
        Assert.Single(Regex.Matches(code, "found\\.Enabled = "));
        Assert.Single(Regex.Matches(code, "BindingFlags\\.SetProperty"));
        Assert.Equal(1, Regex.Count(code, "public static "));
        Assert.Matches(@"public static int Apply\([^)]*\)\s*\{\s*if \(!Environment\.IsPrivilegedProcess\)\s*\{\s*return FirewallResult\.NotElevated;", code);
        Assert.Contains("!FirewallCommand.IsOwn((string?)rule.Name, (string?)rule.Grouping)", code);

        // Solo lo llama el arranque de la copia elevada.
        var callers = Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("FirewallStore.Apply")).Select(Path.GetFileName);
        Assert.Equal(["Program.cs"], callers);
    }

    [Fact]
    public void DefenderStore_OnlyAddsOrRemovesOneExclusion()
    {
        // Con la misma clase de Windows se podría apagar el antivirus o cambiar todos sus ajustes.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "DefenderStore.cs"));
        Assert.Single(Regex.Matches(code, @"new Management\w+\("));
        Assert.Contains("new ManagementClass(Scope, \"MSFT_MpPreference\", null)", code);
        Assert.Single(Regex.Matches(code, @"\.InvokeMethod\("));
        Assert.Equal(["Add", "Remove"], Regex.Matches(code, "Method = \"(\\w+)\"").Select(match => match.Groups[1].Value));
        Assert.Equal(["AddMethod", "RemoveMethod", "string method"], Regex.Matches(code, @"\bChange\(([\w ]+),").Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal));
        Assert.Equal(["input[ColumnOf(item.Kind)] = new[] { item.Value };", "input[\"Force\"] = true;"], Regex.Matches(code, @"input\[.*").Select(match => match.Value.TrimEnd()));
        Assert.Equal(["ExclusionPath", "ExclusionExtension", "ExclusionProcess", "ExclusionIpAddress"], Regex.Matches(code, "\"(Exclusion\\w+)\"").Select(match => match.Groups[1].Value));
        Assert.DoesNotMatch(@"\.Put\(|\.Delete\(", code);
        Assert.Equal(["MessageBoxW"], Regex.Matches(code, @"\bextern\s+\w+\s+(\w+)").Select(match => match.Groups[1].Value));

        // Primero los permisos. Antes de añadir se pregunta, con «No» por defecto, y la ruta se mira antes y después.
        Assert.Matches(@"public static int Run\([^)]*\)\s*\{\s*if \(!Environment\.IsPrivilegedProcess\)\s*\{\s*return DefenderResult\.NotElevated;", code);
        Assert.Matches(@"(?s)private static int Add\(.*ExclusionGuard\.Check\(.*!Ask\(item\.Value\).*ExclusionGuard\.Check\(.*Change\(AddMethod", code);
        Assert.Matches(@"(?s)private static int Remove\(.*!before\.Contains\(item\).*Change\(RemoveMethod", code);
        Assert.Contains("0x4 | 0x30 | 0x100 |", code);
        Assert.Contains("PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification", code);

        Assert.Equal(["Program.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("DefenderStore.Run")).Select(Path.GetFileName));
    }

    [Fact]
    public void AdapterStore_OnlyChangesOnePowerSaving()
    {
        // Con la misma clase de Windows se podría cambiar cualquier ajuste de la tarjeta, como su dirección.
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "AdapterStore.cs"));
        Assert.Equal(
            ["new ManagementObjectSearcher(Scope, $\"SELECT * FROM {PropertyClass}\")", "new ManagementObjectSearcher(PowerScope, $\"SELECT * FROM {PowerClass}\")"],
            Regex.Matches(code, @"new Management\w+\([^)]*\)").Select(match => match.Value));
        Assert.Equal(["MSPower_DeviceEnable"], Regex.Matches(code, @"MSPower_\w+").Select(match => match.Value));
        Assert.Equal(["MSFT_NetAdapterAdvancedPropertySettingData", "MSFT_NetAdapter"], Regex.Matches(code, @"MSFT_\w+").Select(match => match.Value));
        Assert.Equal(2, Regex.Count(code, @"\.Put\(new PutOptions\([^)]*PutType\.UpdateOnly\)\)"));
        Assert.Equal(2, Regex.Count(code, @"\.Put\("));

        // En esa clase están todos los dispositivos del equipo: solo se cambia el de la tarjeta, sacado de la lista de tarjetas.
        Assert.Matches(@"(?s)if \(device\.Equals\(item\[""InstanceName""\] as string, StringComparison\.OrdinalIgnoreCase\)\)\s*\{\s*item\[EnableColumn\]", code);
        Assert.Equal(["card.Device"], Regex.Matches(code, @"(?<!bool )ChangeTurnOff\((\S+),").Select(match => match.Groups[1].Value));
        Assert.Equal(["item[ValueColumn] = new[] { command.Value };", "item[LabelColumn] = withLabel ? FindLabel(item, command.Value) : null;", "item[EnableColumn] = value;"], Regex.Matches(code, @"item\[\w+\] = .*").Select(match => match.Value.TrimEnd()));
        Assert.DoesNotMatch(@"InvokeMethod|\.Delete\(|ManagementClass|\.InvokeMember", code);

        // Primero los permisos; después, que la orden sea exacta y que el controlador ofrezca ese ajuste.
        Assert.Matches(@"(?s)public static int Apply\([^)]*\)\s*\{\s*if \(!Environment\.IsPrivilegedProcess\)\s*\{\s*return AdapterResult\.NotElevated;.*AdapterCommand\.Parse\(.*IsSwitch: true.*Change\(command", code);
        Assert.Equal(1, Regex.Count(code, "public static "));
        Assert.Equal(["Program.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("AdapterStore.Apply")).Select(Path.GetFileName));

        // Lo anotado va en un solo archivo y nunca como administrador.
        var notes = File.ReadAllText(Path.Combine(folder, "AdapterNotes.cs"));
        Assert.Equal(["ExportFile.WriteLines(NotesPath"], Regex.Matches(notes, @"ExportFile\.Write\w*\(\w*").Select(match => match.Value));
        Assert.DoesNotMatch(@"Directory\.(Delete|Move)|FileStream|\bFile\.(Delete|Move|Copy|Write|Append|Create|Open|Replace|Set)", notes);
        Assert.Matches(@"public void Save\([^)]*\)\s*\{\s*if \(Environment\.IsPrivilegedProcess\)\s*\{\s*throw", notes);
    }

    [Fact]
    public void HistoryStore_OnlyWritesItsOwnFiles()
    {
        // Aprobado por el usuario: guardar el historial de recursos en una carpeta propia y borrar solo esos ficheros.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "HistoryStore.cs"));
        Assert.Equal(
            ["File.AppendAllText(path", "File.Delete(Path", "File.Delete(item", "File.Delete(item", "File.WriteAllLines("],
            Regex.Matches(code, @"\bFile\.(Delete|Move|Copy|Write|Append|Create|Open|Replace|Set)\w*\(\w*").Select(match => match.Value).Order(StringComparer.Ordinal));
        Assert.DoesNotMatch(@"Directory\.(Delete|Move)|recursive|FileStream", code);

        // Los cuatro cambios, y ninguno más, empiezan comprobando los permisos.
        Assert.Equal(["Add", "Add", "Clear", "SaveState"], Regex.Matches(code, @"public void (\w+)\([^)]*\)\s*\{\s*ThrowIfElevated\(\);").Select(match => match.Groups[1].Value));
        Assert.Equal(4, Regex.Count(code, @"public void \w+\([^)]*\)\s*\{"));
    }

    [Fact]
    public void JournalStore_OnlyWritesAndDeletesItsOwnFiles()
    {
        // Aprobado por el usuario: los registros detallados, en su carpeta y en la que elija, y borrar los de más de 30 días.
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "JournalStore.cs"));
        Assert.Equal(
            ["File.Delete(file", "File.Delete(file", "File.Delete(file", "File.Delete(open", "File.Delete(path", "File.Move(copy", "File.Move(path", "File.WriteAllBytes(copy", "File.WriteAllBytes(path", "File.WriteAllLines(path"],
            Regex.Matches(code, @"\bFile\.(Delete|Move|Copy|Write|Append|Create|Open|Replace|Set)\w*\(\w*").Select(match => match.Value).Order(StringComparer.Ordinal));
        Assert.DoesNotMatch(@"Directory\.(Delete|Move)|recursive|FileMode\.(Create|Truncate|OpenOrCreate)", code);

        // Lo que borra sale siempre de Find, que solo devuelve los nombres exactos. En la carpeta elegida se mira además su marca.
        Assert.Contains("let day = JournalFormat.ReadDay(file.Name, extension)\n           where day is not null", code.ReplaceLineEndings("\n"));
        Assert.Contains("file.Day < today.Date.AddDays(-JournalFormat.Days) && JournalFormat.IsOurs(ReadStart(file.Path))", code);
        Assert.Equal(4, Regex.Count(code, @"foreach \(var (file|open) in Find\("));

        // Nunca como administrador.
        Assert.Equal(
            ["Append", "Clear", "Close", "Copy", "RemoveOld", "TryFolder", "WriteLines"],
            Regex.Matches(code, @"(\w+)\([^)\n]*\)\s*\{\s*ThrowIfElevated\(\);").Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void RecorderTask_OnlyHandlesItsOwnTaskWithNormalPermissions()
    {
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "RecorderTask.cs"));
        Assert.Single(Regex.Matches(code, "GetTypeFromProgID"));
        Assert.Single(Regex.Matches(code, @"\.RegisterTaskDefinition\(name,"));
        Assert.Single(Regex.Matches(code, @"\.DeleteTask\(name,"));
        Assert.Equal(2, Regex.Count(code, @"\.(RegisterTaskDefinition|DeleteTask)\("));
        Assert.Contains("RunLevel = NormalPermissions;", code);
        Assert.Contains("NormalPermissions = 0;", code);
        Assert.Contains("action.Path = Environment.ProcessPath!;", code);
        Assert.Contains("action.Arguments = argument;", code);

        // Solo dos: la del registro y la de las cuotas, aprobadas por el usuario.
        Assert.Contains("name = $\"WinMessages - {what} ({Environment.UserName})\";", code);
        Assert.Equal(["\"Recursos\", JournalRecorder.Switch", "\"Cuotas\", QuotaKeeper.Switch"], Regex.Matches(code, @"=> new\((.*?, \w+\.Switch)").Select(match => match.Groups[1].Value));
        Assert.Contains("private RecorderTask(", code);
        Assert.Equal(2, Regex.Count(code, @"\)\s*\{\s*ThrowIfElevated\(\);"));
    }

    [Fact]
    public void FolderRemover_ChecksBeforeRemovingAndOnlyRemovesOnce()
    {
        var folder = Path.Combine(FindSourceFolder(), "WinMessages.App");
        var code = File.ReadAllText(Path.Combine(folder, "FolderRemover.cs"));
        Assert.Matches(@"private RemovalResult Remove\([^)]*\)\s*\{[^\n]*\n(\s*//[^\n]*\n)*\s*if \(Check\(path\) is \{ \} reason\)\s*\{\s*throw", code);
        Assert.Contains("Check(string path) => Environment.IsPrivilegedProcess", code);
        Assert.Single(Regex.Matches(code, @"\.DeleteItem\("));
        Assert.Single(Regex.Matches(code, @"\bextern\b"));

        // Sin este aviso, Windows borraría del todo lo que no cabe en la Papelera.
        Assert.Contains("operation.DeleteItem(item, watcher);", code);
        Assert.Contains("return Abort;", code);

        // Solo lo llama el panel, una vez y después de preguntar.
        var panel = File.ReadAllText(Path.Combine(folder, "DiskPanel.cs"));
        Assert.Single(Regex.Matches(panel, @"remover\.RemoveAsync\("));
        Assert.True(panel.IndexOf("if (!Confirm(", StringComparison.Ordinal) < panel.IndexOf("remover.RemoveAsync(", StringComparison.Ordinal));
        Assert.Equal(["DiskPanel.cs"], Directory.GetFiles(folder, "*.cs").Where(path => File.ReadAllText(path).Contains("remover.RemoveAsync(")).Select(Path.GetFileName));
    }

    [Fact]
    public void NativeFunctions_AreOnlyLoadedFromWindows()
    {
        foreach (var assembly in new[] { typeof(LineFormatter).Assembly, typeof(App.MainViewModel).Assembly })
        {
            var paths = assembly.GetCustomAttributes(typeof(DefaultDllImportSearchPathsAttribute), false).Cast<DefaultDllImportSearchPathsAttribute>().Single();
            Assert.Equal(DllImportSearchPath.System32, paths.Paths);
        }
    }

    [Theory]
    [InlineData("WinMessages.App", "if (args is")]
    [InlineData("WinMessages.Cli", "PipeEncoding.From")]
    public void Main_ProtectsTheLibrariesFirst(string project, string next)
    {
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), project, "Program.cs"));
        Assert.InRange(code.IndexOf("NativeLibraries.OnlyFromWindows();", StringComparison.Ordinal), 0, code.IndexOf(next, StringComparison.Ordinal));
    }

    [Fact]
    public void FakeLibraries_AreFoundNextToTheProgram()
    {
        var folder = Directory.CreateTempSubdirectory("WinMessages-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "propia.dll"), "");
            Assert.Empty(NativeLibraries.FindFakes(folder));
            File.WriteAllText(Path.Combine(folder, "BCRYPT.dll"), "");
            Assert.Equal(["BCRYPT.dll"], NativeLibraries.FindFakes(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Elevation_LooksForFakeLibrariesFirst()
    {
        var code = File.ReadAllText(Path.Combine(FindSourceFolder(), "WinMessages.App", "Elevation.cs"));
        Assert.Single(Regex.Matches(code, @"Process\.Start\("));
        Assert.InRange(code.IndexOf("NativeLibraries.FindFakes", StringComparison.Ordinal), 0, code.IndexOf("Process.Start(", StringComparison.Ordinal));
        Assert.InRange(code.IndexOf("NativeLibraries.FindLoaders", StringComparison.Ordinal), 0, code.IndexOf("Process.Start(", StringComparison.Ordinal));
    }

    [Fact]
    public void Elevation_RefusesIfAVariableLoadsForeignCode()
    {
        // Esta no tiene efecto en un programa que ya está en marcha.
        const string Variable = "DOTNET_AltJitName";
        Environment.SetEnvironmentVariable(Variable, "prueba.dll");
        try
        {
            // Primero esto: si no se encontrara, Windows pediría permiso de verdad.
            Assert.Contains(Variable, NativeLibraries.FindLoaders());
            Assert.Contains(Variable, Assert.Throws<InvalidOperationException>(() => new WinMessages.App.Elevation().Restart([])).Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, null);
        }
    }

    [Fact]
    public void Loaders_AreTheVariablesThatRunForeignCode()
    {
        var own = new Dictionary<string, string>
        {
            ["Path"] = @"C:\Windows", ["DOTNET_ROOT"] = @"C:\dotnet", ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1", ["CORECLR_PROFILER"] = "{0}",
            ["CORECLR_ENABLE_PROFILING"] = "0", ["DOTNET_gcServer"] = "1", ["COMPlus_GCName"] = "",
        };
        Assert.Empty(NativeLibraries.FindLoaders([own], new Dictionary<string, string>()));

        var user = new Dictionary<string, string> { ["dotnet_gcpath"] = @"C:\x.dll", ["CORECLR_ENABLE_PROFILING"] = "1", ["COMPlus_DiagnosticPorts"] = "x" };
        Assert.Equal(["COMPlus_DiagnosticPorts", "CORECLR_ENABLE_PROFILING", "dotnet_gcpath"], NativeLibraries.FindLoaders([own, user], new Dictionary<string, string>()));

        // Lo que pone un administrador para todo el equipo vale, si es lo mismo.
        var machine = new Dictionary<string, string> { ["CORECLR_ENABLE_PROFILING"] = "1", ["dotnet_gcpath"] = @"C:\otra.dll" };
        Assert.Equal(["COMPlus_DiagnosticPorts", "dotnet_gcpath"], NativeLibraries.FindLoaders([own, user], machine));
    }

    internal static string FindSourceFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "WinMessages.slnx")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder!.FullName, "src");
    }
}
