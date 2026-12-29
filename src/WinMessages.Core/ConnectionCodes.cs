namespace WinMessages.Core;

/// <param name="Name">Nombre del error en Windows (Winsock).</param>
/// <param name="Netcat">Lo que escribe netcat en Linux ante lo mismo, con su código.</param>
public sealed record ConnectionCode(string Name, string Netcat, string Meaning, string Check);

/// <summary>Significado de los códigos que da Windows al conectar con otro equipo.</summary>
public static class ConnectionCodes
{
    public const int TimedOut = 10060;

    private static readonly PerLanguage<Dictionary<int, ConnectionCode>> KnownTable = new(() => new()
    {
        [10013] = new("WSAEACCES", Tr("Permission denied (código 13)"),
            Tr("Windows no ha dejado salir la conexión."),
            Tr("Mira si el cortafuegos o el antivirus de este equipo la bloquea.")),
        [10049] = new("WSAEADDRNOTAVAIL", Tr("Cannot assign requested address (código 99)"),
            Tr("Esa dirección o ese puerto no sirven como destino."),
            Tr("Comprueba que la dirección esté bien escrita.")),
        [10050] = new("WSAENETDOWN", Tr("Network is down (código 100)"),
            Tr("La red de este equipo no funciona."),
            Tr("Mira en Estado si el adaptador está conectado.")),
        [10051] = new("WSAENETUNREACH", Tr("Network is unreachable (código 101)"),
            Tr("Este equipo no sabe por dónde llegar a esa red."),
            Tr("Mira en Estado la dirección, la máscara y la puerta de enlace. Si el destino es IPv6, puede que tu conexión no lo tenga.")),
        [10053] = new("WSAECONNABORTED", Tr("Software caused connection abort (código 103)"),
            Tr("Este equipo ha cortado la conexión."),
            Tr("Suele ser un antivirus, un cortafuegos o una red que se ha caído a mitad.")),
        [10054] = new("WSAECONNRESET", Tr("Connection reset by peer (código 104)"),
            Tr("El otro lado ha cortado la conexión de golpe."),
            Tr("Puede ser el propio servicio, que no admite a este equipo, o un cortafuegos intermedio.")),
        [10055] = new("WSAENOBUFS", Tr("No buffer space available (código 105)"),
            Tr("A este equipo no le quedan recursos para abrir más conexiones."),
            Tr("Mira si algún programa tiene miles de conexiones abiertas.")),
        [TimedOut] = new("WSAETIMEDOUT", Tr("Connection timed out (código 110)"),
            Tr("Nadie ha contestado a tiempo."),
            Tr("Lo habitual es que un cortafuegos descarte los paquetes en silencio, o que el equipo esté apagado o la IP sea otra.")),
        [10061] = new("WSAECONNREFUSED", Tr("Connection refused (código 111)"),
            Tr("El equipo ha contestado que no: está encendido y accesible, pero nada escucha en ese puerto."),
            Tr("Comprueba en el otro equipo que el servicio esté en marcha y que use ese puerto. Algunos cortafuegos también responden así.")),
        [10064] = new("WSAEHOSTDOWN", Tr("Host is down (código 112)"),
            Tr("El equipo de destino parece apagado."),
            Tr("Comprueba que esté encendido y conectado.")),
        [10065] = new("WSAEHOSTUNREACH", Tr("No route to host (código 113)"),
            Tr("No hay camino hasta ese equipo."),
            Tr("Si está en tu red, puede estar apagado. Si está fuera, mira la puerta de enlace o la VPN.")),
        [11001] = new("WSAHOST_NOT_FOUND", "Name or service not known",
            Tr("Ese nombre no existe."),
            Tr("Comprueba cómo está escrito, o prueba con la IP.")),
        [11002] = new("WSATRY_AGAIN", "Temporary failure in name resolution",
            Tr("El servidor DNS no ha contestado."),
            Tr("Comprueba la conexión y los servidores DNS en Estado.")),
        [11004] = new("WSANO_DATA", "No address associated with hostname",
            Tr("El nombre existe, pero no tiene ninguna dirección."),
            Tr("Comprueba si es el nombre correcto del equipo.")),
    });

    private static Dictionary<int, ConnectionCode> Known => KnownTable.Value;

    public static IReadOnlyCollection<int> All => Known.Keys;

    public static ConnectionCode? Find(int code) => Known.GetValueOrDefault(code);
}
