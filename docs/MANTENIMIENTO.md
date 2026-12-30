# Mantenimiento de WinMessages

Qué hay que hacer, y cada cuánto, para que WinMessages siga funcionando y sea seguro. Es para quien mantiene el programa. [In English](MAINTENANCE.md).

## Por qué hace falta

- **Los `.exe` llevan .NET dentro.** Por eso no hay que instalar nada, pero también por eso Windows Update no arregla ese .NET: cada fallo de seguridad que corrige Microsoft exige publicar otra versión.
- **Windows cambia.** Algunos datos salen de funciones que Microsoft no documenta y que puede cambiar en cualquier actualización.
- **El programa no avisa por su cuenta de que hay una versión nueva.** Lo mira solo cuando alguien pulsa **Buscar versión nueva**, y las anteriores a la 3.47.0 no tienen ese botón.

## Calendario

| Cuándo | Qué | Cuánto se publica |
|---|---|---|
| Cada mes, el miércoles posterior al segundo martes | Pasar `tools\Test-Maintenance.ps1`. Microsoft publica sus correcciones ese martes | Una revisión, si hay algo de seguridad |
| Cada tres meses | Revisión a fondo: lo de abajo | Una revisión, aunque solo sea por .NET |
| Con cada versión anual de Windows | Volver a comprobar lo que no está documentado | Una revisión, si algo falla |
| Cada noviembre | Mirar el soporte de .NET y decidir si se cambia de rama | Una versión menor, si se cambia |
| Cuando alguien informa de un fallo | Según su gravedad, en la tabla siguiente | Una revisión |

## Qué se arregla antes

| Gravedad | Ejemplo | Plazo orientativo |
|---|---|---|
| Urgente | Un fallo de seguridad que afecte a WinMessages, o algo que borre o cambie lo que no debe | En cuanto esté comprobado. Mientras tanto, se avisa en la página de descargas |
| Alta | No se abre, se cierra solo o da un dato falso | Una semana |
| Normal | Una función que falla en algunos equipos | Con la revisión del mes |
| Baja | Textos, aspecto | Con la siguiente versión |

Solo se mantiene la última versión: los arreglos no se llevan a las anteriores.

## La revisión de cada mes

```powershell
powershell -ExecutionPolicy Bypass -File tools\Test-Maintenance.ps1
```

Tarda menos de un minuto, no cambia nada y termina diciendo qué queda pendiente:

| Si sale pendiente | Qué hacer |
|---|---|
| El SDK pone un .NET antiguo | Instalar el SDK nuevo de .NET 10 y publicar una revisión |
| `LICENCIAS.txt` habla de otro .NET | Cambiar las versiones y copiar el `THIRD-PARTY-NOTICES.TXT` del paquete nuevo |
| La copia publicada lleva un .NET antiguo | Publicar una revisión |
| Un paquete con fallos de seguridad | Actualizarlo y publicar una revisión |
| Un paquete con una revisión nueva | Actualizarlo; no hace falta publicar solo por eso |
| Otra compilación de Windows | Hacer la comprobación de abajo y cambiar `$testedBuild` en el script |
| Los documentos no dicen la misma versión | Corregirlos |
| La carpeta `publish` lleva otra versión | Terminar de publicar la versión que hay en el código |
| La firma no corresponde | Repetir `New-Release.ps1`. Si nadie ha tocado la carpeta, averiguar antes qué ha cambiado |

## La revisión a fondo

1. Abrir todas las pestañas con el `.exe` publicado, en claro y en oscuro, en español y en inglés.
2. Medir el arranque, la memoria y el procesador, y compararlos con las cifras anotadas.
3. Comprobar que las páginas de los fabricantes y de Microsoft siguen en su sitio.
4. Leer la guía entera frente al programa y rehacer las imágenes que hayan cambiado, con datos inventados.
5. Probar lo que exige aceptar el permiso de Windows: cortafuegos, procesos en directo, caché, archivos en los que se escribe, antivirus y tarjeta de red.

**Lo que depende de funciones sin documentar**, y hay que mirar tras cada versión anual de Windows: las lecturas de paginación, quién ocupa la caché, la lista de referencias de Procesos y las cabeceras de los volcados del sistema. Si un dato deja de cuadrar, el programa tiene que decir «No disponible», nunca enseñar una cifra dudosa.

## Números de versión

- **Revisión** (3.46.**1**): arreglos y .NET nuevo. No cambia cómo se usa.
- **Menor** (3.**47**.0): funciones nuevas o que cambian de sitio.
- **Mayor** (**4**.0.0): deja de funcionar en algún Windows, o no lee lo que guardaron las versiones anteriores.

Una versión nueva siempre lee los registros de las anteriores mientras duren sus 30 días. Si añade datos, los días antiguos dicen que no constan.

## Documentación

Va con el cambio, no después. Una función no está terminada hasta que lo está en los dos idiomas:

| Archivos | Para quién | Cuándo se tocan |
|---|---|---|
| `README.md` y `README.en.md` | Quien usa el programa y sabe de informática | Con cada función |
| `docs/guia.html` y `docs/guide.html`, y sus PDF | Quien no sabe de informática | Con cada función |
| `docs/LEEME.txt` y `docs/README.txt` | Quien recibe el ZIP | Si cambian los requisitos, las conexiones o las pestañas |
| `docs/CAMBIOS.md` y `docs/CHANGELOG.md` | Quien duda si actualizar | Con cada versión |
| `docs/LICENCIAS.txt` | Todos | Si cambia .NET o un paquete |
| `docs/MANTENIMIENTO.md` y `docs/MAINTENANCE.md` | Quien mantiene el programa | Si cambia esta forma de trabajar |

Las pruebas fallan si a una traducción le falta un texto, un apartado o una imagen.

## Publicar una versión

1. Cambiar la versión en los dos `.csproj`, los README, las guías y las dos listas de cambios.
2. Pasar todas las pruebas, en 64 y en 32 bits, y las que leen este equipo.
3. Publicar los cuatro `.exe`, abrir sus pestañas y analizarlos con Microsoft Defender.
4. Crear los PDF y, al final, pasar `tools\New-Release.ps1`, que firma y crea los ZIP. Cualquier cambio posterior obliga a repetirlo.
5. Comprobar los dos ZIP con `winmessages --verify`, mejor con el programa de la versión **anterior**.
6. Subirlos a la página de versiones con sus novedades en los dos idiomas, descargarlos desde ahí y comprobar que son iguales.

**Si una versión sale mal**, se marca como preliminar en la página de versiones, para que la recomendada vuelva a ser la anterior, y se publica el arreglo con otro número. Nunca se cambian los archivos de una versión ya publicada.

**El botón Buscar versión nueva** lee la que GitHub marca como última, y espera que se llame `v` y tres números, como `v3.47.0`. Si el repositorio cambia de nombre o deja de ser público, dejará de funcionar en las copias ya repartidas.

**La clave de firma** está solo en el usuario de Windows de quien la creó y no se puede copiar. Si se pierde ese usuario, hay que crear otra, y las copias antiguas dirán que las nuevas no son auténticas: habría que avisarlo en la página de versiones.

## Hasta cuándo

| Pieza | Fecha | Qué hacer |
|---|---|---|
| .NET 10 | Soporte hasta el 14 de noviembre de 2028 | Pasar a .NET 12, que también tendrá soporte largo, cuando lleve unos meses publicado. Sale previsiblemente en noviembre de 2027 |
| .NET 11 | Soporte corto | No usarlo |
| Windows 10 | Microsoft ya no le da soporte general | Se mantiene mientras .NET siga abriéndose en él. Quitarlo sería una versión mayor |
| Windows de 32 bits | Solo existe en Windows 10 | Se dejará a la vez que Windows 10 |

## Cómo enterarse de una versión nueva

Con el botón **Buscar versión nueva**, abajo en la ventana, desde la 3.47.0. En la [página de versiones](https://github.com/umadejo/WinMessages-/releases) están todas. Con una cuenta de GitHub, **Watch**, **Custom** y **Releases** envía un correo con cada una. Sin cuenta sirve cualquier lector de noticias, con la dirección `https://github.com/umadejo/WinMessages-/releases.atom`.
