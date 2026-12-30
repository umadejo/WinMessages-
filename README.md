# WinMessages

**Español** · [English](README.en.md)

Muestra los registros de eventos de Windows en una sola línea de tiempo, al estilo de `/var/log/messages` en Linux. Haces una toma, lees el resultado y, si quieres datos nuevos, la repites. La ventana muestra además el estado de la red y los dispositivos con problemas. Hay dos programas, que leen lo mismo:

| Programa | Para qué |
|---|---|
| `WinMessages.App.exe` | Ventana con filtros, detalle de cada evento y grupos desplegables |
| `winmessages.exe` | Línea de comandos, para consultas rápidas y scripts |

Los ejemplos y las imágenes de esta página usan eventos inventados.

Si no tienes conocimientos técnicos, empieza por la [guía para todos](docs/Guia-WinMessages.pdf).

## Empezar

Copia el programa que prefieras donde quieras y ejecútalo. No hace falta instalar nada, ni .NET, ni ser administrador. Necesita Windows 10 (1809 o posterior) u 11.

Hay dos versiones, con las mismas funciones salvo lo que se indica:

| Archivo | Para |
|---|---|
| `WinMessages-VERSIÓN-64bits.zip` | Windows de 64 bits, casi todos los actuales |
| `WinMessages-VERSIÓN-32bits.zip` | Windows 10 de 32 bits |

Para saber cuál necesitas, mira **Tipo de sistema** en Configuración > Sistema > Acerca de (en Windows 11, Información). La de 32 bits no puede decir quién ocupa la caché y usa como mucho 2 GB de memoria. En un Windows de 64 bits también funciona, pero la ventana avisa de que te conviene la otra.

Los programas no llevan una firma de pago, así que Windows puede mostrar una advertencia la primera vez. Sí llevan la firma propia de WinMessages, con la que puedes [comprobar que nadie los ha cambiado](#comprobar-que-es-auténtico).

Para llevarlo a otro equipo, copia el ZIP que le corresponda: contiene los dos programas, las instrucciones y la guía para todos en español y en inglés, y la plantilla para añadir [otros idiomas](#idiomas).

## La ventana

![Ventana de WinMessages con eventos agrupados y el detalle de uno](docs/ventana.png)

Al abrirse muestra las últimas 24 horas de los registros System y Application, con lo más reciente arriba.

- **Refrescar:** pulsa **Actualizar** o F5. Los filtros se aplican en ese momento, no mientras escribes. Esc cancela la lectura.
- **Filtrar por fechas:** escribe en **Desde** y **Hasta**, o pulsa el calendario que tienen al lado, y después **Actualizar**. Puedes añadir la hora, como `2026-12-27 10:15`. Si en Hasta pones solo el día, se incluye entero. Para quitar las fechas, elige otro rango.
- **Si no hay resultados:** la lista lo dice e indica qué filtros estaban activos.
- **Ver un evento:** elígelo y debajo aparecen su mensaje completo, una explicación si es un evento conocido, sus datos y el XML original.
- **Leer más registros:** en **Incluir también** puedes marcar Security, CBS, DISM, Dispositivos y Wifi. Se leen al actualizar. Los de wifi llevan el nombre de las redes.
- **Agrupar repetidos:** junta los eventos iguales e indica cuántas veces aparecen. Despliega un grupo con la flecha, con doble clic o con las teclas derecha e izquierda.
- **Ocultar lo que estorba:** haz clic derecho en un evento y elige **Ocultar este evento** o **Ocultar este proveedor**. Se añade al campo **Ocultar**, donde puedes cambiarlo o borrarlo; después, actualiza. No se guarda al cerrar la ventana.
- **Ordenar:** pulsa el título de una columna. No se puede con los grupos activados.
- **Exportar:** guarda la toma completa en CSV o texto, agrupada si la casilla está marcada.
- **Cambiar el idioma:** abajo a la derecha, en **Idioma / Language**. La ventana se vuelve a abrir en el mismo sitio, con tus filtros, y lee los datos de nuevo. Al abrir el programa se usa el idioma de Windows. Más en [Idiomas](#idiomas).
- **Cambiar el tema:** abajo a la derecha, elige **Claro**, **Oscuro** o **Como Windows**, que es lo normal al abrir. La elección dura hasta que cierras la ventana.

![La misma ventana con el tema oscuro](docs/ventana-oscura.png)

### La pestaña Red

![Pestaña Red con dos avisos](docs/red.png)

Muestra la configuración y el estado de la red de este equipo. Se lee al abrirla y cada vez que pulsas **Actualizar red**; la columna de la derecha dice qué ha cambiado desde la lectura anterior.

- **Datos:** IP, máscara, puerta de enlace, DNS, DHCP, dirección física, velocidad, tamaño máximo (MTU) y jumbo frames de cada adaptador conectado.
- **Paquetes:** enviados, recibidos, con error y descartados. Los paquetes TCP reenviados son de todo el equipo y dan una idea de cuántos se pierden; no dicen dónde.
- **Conviene revisar:** avisa si algo se sale de lo normal, como una ventana TCP restringida, muchos errores o un tamaño de paquete que no cuadra. Los límites son orientativos. Esta pestaña no cambia nada.

Leer el estado no envía nada a la red. **Copiar** lleva tus direcciones: revísalo antes de compartirlo. La línea de comandos no tiene esta función.

#### Conexiones

![Conexiones con el programa que usa cada puerto](docs/conexiones.png)

En **Conexiones** está cada puerto en uso con el programa que lo tiene, como `netstat -ano` pero con nombres. Se lee al abrirla y al pulsar **Actualizar conexiones**, y no hace falta ser administrador.

- **Puertos abiertos** son los que esperan a que alguien se conecte; **Conexiones en curso**, las TCP que tienen otro lado.
- **Buscar** admite un programa, un servicio, una IP o un estado. Si escribes un número, busca ese puerto o ese PID exactos.
- **Al elegir una fila** sale dónde está el programa, qué significa el estado y si el puerto admite conexiones de otros equipos o solo de este.
- En los `svchost.exe` se indican los servicios de Windows que hay dentro.

Varios programas pueden compartir un puerto: salen todos. El uso que aparece junto al puerto, como HTTPS, es el habitual, no una comprobación. En UDP no se muestra el equipo remoto, aunque en algunos casos `netstat` sí lo da. Windows no da la ruta de algunos programas del sistema si no eres administrador. **Copiar** lleva lo que se ve en la lista: revísalo antes de compartirlo.

#### Dispositivos

![Dispositivos de una red inventada](docs/dispositivos.png)

**Dispositivos** lista quién está conectado a tu red. No busca nada hasta que pulsas **Buscar dispositivos**; en una red de casa normal tarda unos segundos y, en las más grandes, unos 20. Se puede cancelar.

- **Wifi y cable salen juntos.** Quién va por cada uno solo lo sabe el router: míralo en su página de configuración. Los de la wifi de invitados normalmente no salen.
- **La lista puede no estar completa.** Un dispositivo dormido o apagado no contesta. Si falta un móvil, enciende su pantalla y vuelve a buscar.
- **«Conectado, sin contestar al ping»** es normal en móviles y equipos con cortafuegos.
- **«MAC privada»** significa que el dispositivo se ha inventado su dirección física. Es lo habitual en móviles y no indica un intruso.
- **Sin nombre:** la red no lo da. Compara la MAC con la que sale en los ajustes de tus dispositivos.

Envía un ping a cada dirección de tu red privada, hasta 1.024, y pregunta a tu DNS el nombre de cada dispositivo que encuentra; si tu DNS no lo sabe, Windows puede preguntárselo al propio dispositivo. Los pings no salen de tu red y no se prueban puertos. Úsalo solo en tu red o si tienes permiso: en la de una empresa puede hacer saltar una alarma. Como administrador no está disponible. **Copiar** lleva las direcciones y los nombres: revísalo antes de compartirlo.

#### Pruebas

![Prueba de ruta, con cada salto explicado](docs/pruebas.png)

En **Pruebas**, elige una, escribe el equipo y pulsa **Probar**. Si no escribes otro, propone tu puerta de enlace.

| Prueba | Qué dice |
|---|---|
| **Ping** | Cuántos paquetes se pierden y cuánto tarda la respuesta |
| **Ruta (traceroute)** | Por qué equipos pasan los paquetes, qué hace cada uno y hasta dónde llegan, como `tracert` |
| **Tamaño máximo** | El paquete más grande que llega sin partirse. Sirve para comprobar los jumbo frames |
| **Puertos TCP** | Si cada puerto del otro equipo está abierto, cerrado o no responde |
| **Puertos UDP** | Si responde o lo rechaza. El silencio no aclara nada: puede estar abierto o bloqueado |
| **Conexión detallada (TCP)** | Conecta con un puerto y explica cada paso, como `nc -vvv ip puerto` |

Los campos solo admiten lo que se puede probar: del 1 al 20 en paquetes, puertos del 1 al 65535 (20 como máximo) y nombres o IP normales, sin símbolos ni otros alfabetos. Si algo no se admite, no se escribe y sale el motivo debajo.

Cada prueba va a un solo equipo, con un máximo de 20 paquetes o 20 puertos, y se puede cancelar. Prueba solo equipos tuyos o que tengas permiso para comprobar. No sirve para saber si un puerto de tu router está abierto desde internet: eso hay que mirarlo desde fuera.

En la ruta, cada salto es un equipo por el que pasa el paquete. Que uno no conteste es normal: si después aparece otro, es que deja pasar los paquetes. Si los últimos callan, la prueba dice cuál es el último que contesta, pero no puede distinguir un corte de un destino que no responde al ping. Busca hasta 19 saltos y puede tardar unos 15 segundos.

Junto a la IP sale el nombre del equipo, si tiene. Suele dar pistas del operador o la ciudad, pero lo escribe su dueño y puede no ser exacto. Para saberlo, el programa pregunta a tu servidor DNS por la dirección de cada salto que contesta.

La conexión detallada muestra el código que da Windows, lo que escribiría netcat, qué significa y qué mirar. También el saludo del servicio, si lo hay: lo escribe el otro equipo y puede no ser cierto. Los resultados más habituales:

| Windows | netcat en Linux | Qué significa |
|---|---|---|
| Conexión abierta | `open`, `succeeded` | Algo escucha en ese puerto y acepta conexiones |
| 10061 | `Connection refused` (111) | El equipo responde, pero nada escucha en ese puerto |
| 10060 | `Connection timed out` (110) | Nadie contesta: un cortafuegos, un equipo apagado u otra IP |
| 10065 | `No route to host` (113) | No hay camino hasta ese equipo |
| 10051 | `Network is unreachable` (101) | Tu equipo no sabe llegar a esa red |
| 10054 | `Connection reset by peer` (104) | El otro lado corta la conexión |
| 10013 | `Permission denied` (13) | Algo la bloquea en tu equipo, como el cortafuegos |
| 11001 | `Name or service not known` | Ese nombre no existe |
| Cierre sin datos | Termina solo (EOF) | El servicio acepta la conexión y la cierra sin decir nada |

#### Cortafuegos

![Cortafuegos con dos reglas inventadas](docs/cortafuegos.png)

**Cortafuegos** cambia la configuración de Windows. Todo se confirma antes y Windows pide permiso de administrador para cada cambio; la ventana sigue sin permisos.

- **Puertos abiertos:** la lista de arriba dice qué programa tiene cada puerto, cuántas conexiones hay ahora y si una de tus reglas le afecta. Los marcados **Solo para este equipo** no necesitan regla. En UDP no se puede saber si se usa.
- **Crear una regla:** elige si bloquea o permite, el protocolo, los puertos, el programa y a quién afecta, y pulsa **Crear regla**. Si eliges un puerto de la lista de arriba, sus datos se rellenan solos.
- **Desde Conexiones:** elige un puerto abierto y pulsa **Bloquear puerto** o **Permitir puerto**. La confirmación enseña la regla completa. Bloquear afecta a todos los equipos y permitir, solo a los de tu red; para otra cosa, créala en Cortafuegos.
- **Activar, desactivar o borrar:** solo se puede con las reglas creadas aquí. Las de Windows y las de otros programas no se tocan.
- **Apagar o encender el cortafuegos:** cambia las tres redes de Windows a la vez, privada, pública y de empresa. Apagado, otros equipos pueden intentar conectarse a cualquier puerto abierto, y sigue así aunque reinicies. Mientras el programa lo vea apagado, sale un aviso arriba.

Las reglas son de entrada: deciden quién puede conectarse a este equipo, no lo que sale de él, y no abren puertos en el router. Si una regla permite y otra bloquea, gana la que bloquea. Bloquear algunos puertos deja sin funcionar partes de Windows, como el 445 y las carpetas compartidas: la confirmación lo avisa en los casos conocidos. Con otro cortafuegos o antivirus, o en un equipo de empresa, los cambios pueden no tener efecto.

#### Uso

![Uso de la red con programas inventados](docs/uso.png)

**Uso** muestra en vivo cuánto se descarga y se sube, segundo a segundo, y qué procesos usan la red. El porcentaje es la parte de cada proceso en todo lo que este equipo mueve por la red en ese momento.

- **Ver procesos en directo** enseña los procesos segundo a segundo. Windows pide permiso de administrador cada vez, porque solo así da ese dato. Se mide hasta que pulsas **Dejar de medir procesos** o cierras la ventana, también si cambias de pestaña.
- **Sin ese permiso** la gráfica funciona igual, pero la lista tarda uno o dos minutos en salir y cambia una vez por minuto.
- **Bajada contratada:** escribe la de tu tarifa para saber qué parte de tu conexión se usa. Si no, se compara con la velocidad del cable o del wifi, que es lo que conoce Windows. No se guarda.
- Elige un proceso para ver su parte en azul, o pulsa en la gráfica para ver quién usaba la red entonces. **Ver todo el periodo** quita la elección. Con el ratón sobre la lista, las filas no cambian de sitio.
- **Últimas 24 horas** y **Últimos 7 días** muestran lo que Windows ya tiene anotado: no hay que activar nada.
- **(resto: cabeceras y tráfico sin proceso)** no es un programa: es la diferencia entre lo que pasa por el cable o el wifi y lo que Windows asigna a cada proceso. Ahí van las cabeceras de los paquetes, los pings, los avisos entre aparatos de tu red y las máquinas virtuales. Lo normal es que sea poco durante una descarga; con la red casi parada puede tener un porcentaje alto. Solo sale en **Ahora**.
- No se ve lo que gastan otros aparatos de la casa.

#### Latencia

![Latencia con una medida inventada](docs/latencia.png)

**Latencia** sirve para saber si los tirones de un juego son de tu red. Pulsa **Empezar**, juega con normalidad y pulsa **Parar** cuando los hayas notado. Puedes minimizar la ventana: sigue midiendo.

Cada segundo pregunta a tu router y a un equipo de internet cuánto tardan en contestar. Si conoces la dirección del servidor del juego, puedes añadirla. Un tirón es una respuesta que se pierde o que tarda bastante más de lo normal en tu conexión, y la conclusión depende de quién fallaba:

| Qué falla | Qué apunta |
|---|---|
| También tu router | Tu wifi, el cable o el propio router |
| Tu router va bien, internet no | Tu proveedor, o la conexión llena. La lista dice qué programas la usaban entonces |
| Solo el servidor del juego | El servidor, o el camino hasta él |
| Nada | Tu conexión no parece la causa: mira el servidor del juego o el propio PC, en **Recursos** y **Temperaturas** |

Para saber qué programa usaba la red en el segundo del tirón, y no solo en ese minuto, pulsa también **Ver procesos en directo** antes de jugar.

Qué no puede decir:

- No mide el retraso del juego, sino el de la conexión. Muchos servidores de juegos no contestan a estas pruebas.
- Que un router tarde a veces en contestar no es un fallo si internet va bien: se indica, pero no cuenta.
- Si otro aparato de la casa llena la conexión, se verán los tirones, pero no qué aparato es.

Envía un ping pequeño por segundo a cada equipo, sin datos tuyos y durante 3 horas como máximo. El equipo de internet es `1.1.1.1`, de Cloudflare, y se puede cambiar. Las medidas no se guardan: usa **Copiar** antes de cerrar la ventana.

### La pestaña Componentes

![Pestaña Componentes con tres dispositivos inventados](docs/componentes.png)

Lista los dispositivos en los que Windows marca un problema ahora mismo, como el Administrador de dispositivos, con lo que significa su código y qué mirar. Las averías salen primero; uno desactivado a mano aparece como «No es una avería». Pulsa **Actualizar componentes** para volver a leer. El programa no cambia nada en los dispositivos.

**No todos los fallos salen aquí.** Un componente que falla a ratos puede no tener aviso y dejar solo un evento: en **Eventos**, busca avisos y errores de `Display` o del controlador de la gráfica, `disk` o `WHEA-Logger`. Si no deja ningún evento, como un juego que va lento o una imagen con defectos, el programa no puede verlo.

#### Controladores

![Controladores con uno más nuevo en Windows Update](docs/controladores.png)

**Controladores** compara los que tienes con los que ofrece Windows Update, y lleva a la página oficial para el resto. No descarga ni instala nada, y no se conecta a internet: lee lo que encontró Windows en su última búsqueda, cuya fecha aparece abajo.

- **Hay uno más nuevo:** se instala desde Windows Update. **Abrir Windows Update** lleva a esa pantalla.
- **Windows no ofrece otro:** no asegura que tengas el último, porque Windows suele ir por detrás del fabricante, sobre todo en las gráficas. Para salir de dudas, compara la versión con la de su página.
- **Abrir página oficial** lleva a la del fabricante del componente elegido, en tu navegador. Si no la conoce, a la del equipo o la placa.
- **Soporte de…** lleva a la del fabricante del equipo o de la placa. En un portátil suele ser la mejor opción.
- En las gráficas NVIDIA se indica también el número con el que sale en su web, por ejemplo 621.47.

Una fecha antigua no significa que el controlador sea viejo: Intel, por ejemplo, pone a propósito 1968 en algunos. Los de Microsoft se actualizan con Windows y solo se ven al marcar la casilla. Como administrador no se abren páginas.

### La pestaña Volcados

![Pestaña Volcados con cinco volcados inventados](docs/volcados.png)

Cuando hay un pantallazo azul, o a veces cuando un programa se cierra solo, Windows guarda un volcado: un fichero `.dmp` con lo que estaba pasando. **Volcados** los reúne y los explica, sin WinDbg, sin instalar nada y sin internet.

- **La lista** dice cuándo fue, qué falló, el código del error y en qué módulo. Un módulo es un programa, una biblioteca o un controlador.
- **Resumen** explica el error, qué conviene mirar y qué módulos estaban en la pila, que es la cadena de llamadas en el momento del fallo.
- **Módulos** es la lista de los que estaban cargados, con su versión si el volcado la lleva.
- **Abrir otro fichero…** sirve para un volcado de cualquier carpeta, también de otro equipo.

Busca en las carpetas donde los deja Windows, incluida la que tengas configurada para los pantallazos. Algunos solo se pueden leer como administrador: si los hay, sale un aviso con el botón **Abrir como administrador**.

El módulo donde falla no siempre es el culpable, y el programa no lo da por hecho. Tampoco muestra los nombres de las funciones, para lo que hace falta un depurador. De los volcados de memoria grandes del sistema (`MEMORY.DMP`) solo saca el error, sin módulos, y los de un Windows de 32 bits no los lee. Los volcados no se cambian, copian ni borran. Un `.dmp` puede contener datos personales que estaban en la memoria: no lo compartas con cualquiera.

### La pestaña Recursos

![Pestaña Recursos en directo, con datos inventados: una barra por núcleo, la memoria y los programas](docs/recursos-ahora.png)

![Quién ocupa la caché, con datos inventados: archivos por programa y el que más ocupa](docs/recursos-cache.png)

![Pestaña Recursos con una semana inventada y un programa destacado](docs/recursos.png)

**Recursos** dice qué programas usan más procesador y memoria. Los procesos de un mismo programa se suman, y el tanto por ciento es sobre todo el procesador.

- **Ahora** muestra barras horizontales en directo, al estilo de `nmon`, que se actualizan cada 2 segundos:
  - **Procesador:** una barra por núcleo lógico, de 0 a 100. En azul, lo que gastan los programas (Usuario); en naranja, Windows y los controladores (Sistema). La flecha marca el máximo desde que abriste la pestaña, y **Poner máximos a cero** la reinicia.
  - **Memoria RAM:** en verde y siempre a la vista, una barra para lo que está en uso, otra para la caché, que Windows libera en cuanto hace falta, y otra para lo libre. La cuarta, **Paginado en disco**, es lo que Windows ha pasado de la RAM al archivo de paginación, y se mide sobre el tamaño de ese archivo. Es lo guardado, no lo que se está moviendo: puede haber cientos de MB sin que nadie los pida, y así no frenan el equipo. Lo que está en uso y la paginación llevan también la flecha del máximo.
  - **Leen ahora del disco lo que no está en la RAM:** en morado, los 5 programas que más lo hacen y cuántas veces por segundo. Es lo que frena el equipo cuando falta memoria. Abrir un programa también cuenta, porque Windows lo carga del disco: importa si se mantiene con la RAM casi llena. En una ventana estrecha está debajo de los núcleos.
  - La columna **Lecturas por paginación** de la lista suma esas lecturas desde que abriste la pestaña. Windows no dice cuánto tiene cada programa dentro del archivo de paginación, solo el total.
  - **Ver quién ocupa la caché…** cambia la lista de programas por otra que reparte la caché. Windows pide permiso de administrador, porque sin él solo da el total; una copia del programa sin ventana lee una vez y se cierra. No vacía la caché, no guarda nada ni lee el contenido de tus archivos: solo cuáles son y cuánto ocupan. Casi todo suelen ser archivos leídos hace poco, juntos por la carpeta del programa al que pertenecen; Windows no anota quién los leyó. Tener mucha caché es bueno: acelera el equipo y se libera sola.
  - Al cambiar de pestaña o de periodo, o al minimizar la ventana, deja de leer.
  - La lista de programas de debajo no va en directo: se mide durante un segundo al abrir la pestaña y cada vez que pulsas **Actualizar recursos**.
- **Últimas 24 horas** y **Últimos 7 días** muestran la gráfica y la media de cada programa. Elige uno en la lista y su línea sale en azul sobre la de todo el equipo.
- **Pulsa en un punto de la gráfica** para ver quién consumía en ese momento. Con el teclado, muévete con las flechas. **Ver todo el periodo** lo quita.

Windows no guarda este historial, así que hay que activarlo con **Activar registro**. Desde entonces, y solo mientras tengas la sesión abierta, el programa sigue en marcha sin ventana. Aquí se ve una anotación cada 5 minutos, con los que más consumen; el detalle, segundo a segundo, está en [Registros](#la-pestaña-registros). La gráfica empieza vacía y se completa en una semana.

- Lo anotado se queda en tu equipo, en `%LOCALAPPDATA%\WinMessages\Recursos`: la hora, los nombres de los programas, cuánto usaban y las temperaturas. Ocupa unos 2 MB, y lo de hace más de 7 días se borra al seguir anotando.
- **Desactivar registro** quita la tarea programada y conserva lo anotado. **Borrar historial** borra lo anotado. Los dos preguntan antes.
- Para mover el programa a otra carpeta, pulsa antes **Desactivar registro**, porque sigue en marcha. Después actívalo otra vez.
- Los huecos de la gráfica son ratos con el equipo apagado o suspendido. La línea de un programa se corta cuando no estaba entre los que más consumían.

### La pestaña Temperaturas

![Pestaña Temperaturas con componentes y valores inventados](docs/temperaturas.png)

**Temperaturas** muestra la actual, la media, la máxima y la mínima de la gráfica y de los discos, con el límite que marca su fabricante, si lo dice. Con un componente a menos de 10 grados de su límite, la columna **Estado** lo avisa. La columna **Tipo** dice cuál es la tarjeta gráfica y cuáles son discos.

- **Mientras ves la pestaña** se lee cada 5 segundos. Al cambiar de pestaña o minimizar la ventana, deja de leer.
- **Elige el periodo:** desde que abriste la pestaña, las últimas 24 horas o los últimos 7 días. Los dos últimos necesitan el registro.
- **Elige un componente** y abajo sale su gráfica. Con el ratón o las flechas ves cada lectura.

El registro es el mismo de **Recursos**: con **Activar registro** se anotan a la vez el consumo y las temperaturas. Aquí se ve una anotación cada 5 minutos: una subida breve entre dos no queda recogida, pero sí en **Registros**, que la guarda cada 5 segundos. **Borrar historial** borra este historial y el de Recursos, no los registros detallados.

**No salen el procesador, la memoria ni la placa base.** Windows no da su temperatura real sin instalar un controlador, y este programa no instala ninguno. Algunas gráficas y discos tampoco la dan.

### La pestaña Registros

![Pestaña Registros con un día inventado: procesador, memoria, disco y red, y los programas de ese rato](docs/registros.png)

![Pestaña Núcleos de Registros: una gráfica pequeña para cada uno de los 28 núcleos, durante 10 minutos](docs/registros-detalle.png)

![Pestaña Paginación de Registros con datos inventados: lo leído del disco a la RAM y lo escrito de la RAM al disco, y debajo qué programas necesitaron leer](docs/registros-paginacion.png)

![Pestaña Disco de Registros con datos inventados: lo leído y lo escrito, y debajo cuánto ha pedido cada programa y a qué hora hizo más](docs/registros-disco.png)

**Registros** guarda qué hacía el equipo en cada segundo, para examinarlo después, al estilo de `nmon`. Está desactivado hasta que pulsas **Activar registro**, en **Registro y carpeta**.

Anota el procesador y cada núcleo, la memoria RAM, la paginación, el disco, la red y todos los programas. Las temperaturas, cada 5 segundos. También puedes elegir una muestra cada 5 segundos, cada 10 o cada minuto.

**Las pestañas:** **Resumen** junta las gráficas que marques. Las demás dejan todo el sitio a un solo elemento, con sus medidas por separado: **Procesador (CPU)**, **Núcleos**, **Memoria RAM**, **Paginación**, **Disco**, **Red** y **Temperaturas**. Al cambiar de una a otra se conservan el día, el rato y el momento elegido, para comparar el mismo pico.

**Para mirarlas:**

- Elige un día, o **Abrir archivo…** para ver el de otro equipo.
- La zona rellena es la media, y la línea fina, el máximo. Así se ve un pico de un segundo aunque mires el día entero.
- **Arrastra sobre una gráfica** para ampliar ese rato. También con **Acercar**, **Alejar** y las flechas ◀ ▶, o con Ctrl y la rueda del ratón.
- **1 minuto, 10 minutos, 1 hora** y **6 horas** enseñan ese rato alrededor de lo que estás viendo. De cerca, cada muestra lleva un punto: con una por segundo, ese es el máximo detalle.
- La lista de abajo dice qué programas trabajaban en el tramo que se ve. **Pulsa en un punto** y enseña solo ese segundo. Elige un programa y su línea sale en azul.
- **La lista cambia con la pestaña.** Dice quién ha hecho más de eso y a qué hora fue su máximo: el procesador, la memoria y cuánto ha crecido, las lecturas de paginación, lo pedido al disco o la red. **Ir a su máximo** enseña ese momento. El **Resumen** nombra al que más de cada cosa.
- **Pasa el ratón por una gráfica** y la nota dice también los tres programas que más hacían entonces.
- **Ocultar programas** quita esa lista y deja más alto a las gráficas.
- En **Núcleos** hay una gráfica por núcleo, todas de 0 a 100 %. Pulsa una, o elígela en la lista, para verla en grande. En **Resumen** salen como una fila por núcleo: cuanto más color, más trabajaba.
- **Copiar** da las medias, los máximos y los programas de lo que se ve.

**Qué se sabe y qué no:**

- **Paginación** separa lo leído del disco a la RAM de lo escrito de la RAM al disco. De lo leído se sabe qué programa lo necesitaba. Lo escrito lo saca Windows por su cuenta para dejar sitio, y no dice de qué programa era.
- **Disco:** las gráficas son lo que mueve el disco, y la lista, lo que pide cada programa, que puede sumar más.
- **Red:** Windows da la de cada programa por minutos, no por segundos.
- **Núcleos** y **Temperaturas:** Windows no dice qué programa usa cada núcleo ni cuál calienta cada pieza. La lista enseña quién usaba el procesador.
- Los días grabados antes de la versión 3.46.0 no dicen quién usaba el disco ni la red.

**Dónde se guarda:**

- En `%LOCALAPPDATA%\WinMessages\Registros`, un archivo comprimido por día. Ocupa unos 7 MB al día, y se guardan 30 días. Dentro hay texto con tabuladores: se puede abrir también con 7-Zip.
- **Usar esta carpeta** los copia además a otra carpeta, a otro disco, a un NAS o a una carpeta compartida de Windows, como `\\NAS\registros`. Se copian cada hora, en una subcarpeta con el nombre del equipo, y los días terminados pasan a estar solo allí. Si el otro equipo está apagado, se sigue anotando aquí y se vuelve a intentar.
- **Probar carpeta** comprueba paso a paso si se encuentra el equipo, si comparte archivos, si se puede entrar, escribir y leer, y cuántos días caben. Dice qué paso falla y qué mirar.
- Si pide contraseña, pulsa **Abrir carpeta** y escríbela en el cuadro de Windows, marcando **Recordar mis credenciales**. WinMessages no la ve ni la guarda.

**Mientras está activado**, WinMessages sigue en marcha sin ventana: usa alrededor del 3 % de un núcleo del procesador y unos 65 MB de memoria. Para cambiar el programa por otra versión, pulsa antes **Desactivar registro**: Windows no deja sustituir un programa en uso.

Los registros llevan el nombre del equipo y los de tus programas. No llevan títulos de ventanas, archivos ni páginas.

### Disco, dentro de Registros

La pestaña **Disco** está en **Registros** y tiene tres apartados: **Historial**, con lo anotado; **Quién escribe ahora**, en directo, y **Espacio por carpetas**. Los dos últimos no necesitan que el registro esté activado.

#### Espacio por carpetas

![Apartado Espacio por carpetas con una carpeta inventada](docs/disco.png)

**Espacio por carpetas** dice qué carpetas y archivos ocupan más. Elige una unidad y pulsa **Analizar**, o **Analizar una carpeta…**. No abre ningún archivo: solo suma tamaños.

- **El mapa** tiene un rectángulo por cada cosa que hay en la carpeta, tan grande como lo que ocupa. Un clic lo elige y dos entran en la carpeta. **Subir** vuelve atrás.
- **La lista** muestra el contenido de la carpeta, las carpetas más grandes o los archivos más grandes, a cualquier profundidad. Se salta las carpetas que son casi solo otra de dentro.
- **Abrir en el Explorador** enseña lo elegido en su sitio, sin abrirlo.

Para liberar espacio, elige una carpeta. Los dos botones preguntan antes, con la ruta, el tamaño y el número de archivos que tiene en ese momento:

- **Mover a la Papelera…** permite recuperarla. El espacio queda libre cuando vacías la Papelera. Si no cabe en ella, avisa y no borra nada.
- **Borrar definitivamente…** no se puede deshacer.

Solo se borran carpetas, y no todas: quedan fuera las de Windows, los programas instalados, las unidades enteras, las de otros usuarios y las principales de tu usuario, como Documentos o Escritorio, aunque sí se puede con las de dentro. Los enlaces a otras carpetas no se siguen. Como administrador no se borra nada.

La suma puede no coincidir con la de Windows: hay carpetas que solo ve un administrador, y algunos archivos de Windows se cuentan más de una vez. Lo que OneDrive tiene solo en la nube no se cuenta.

#### Quién escribe ahora

![Apartado Quién escribe ahora con programas inventados](docs/quien-escribe.png)

**Quién escribe ahora** dice, segundo a segundo, qué programas escriben y leen en el disco. No pide permisos, solo mide mientras lo ves y no guarda nada.

- **La gráfica** muestra en gris lo que escribe y lee el disco de verdad en los últimos 5 minutos. Al elegir un programa en la lista, su parte sale en azul. Pulsa un momento para ver quién escribía en ese segundo, y **Ver todos** para volver.
- **Pide escribir** es la media de los últimos 3 segundos, con su parte de lo que piden todos los programas. **Total pedido escribir** cuenta desde que abriste el apartado, y **Poner los totales a cero** vuelve a empezar.

**Los programas pueden sumar más que el disco.** Windows retiene en la memoria una parte de lo que mandan guardar, y cuenta también lo que unos programas se pasan a otros. Al revés, no cuenta los archivos que un programa abre directamente en la memoria. Tómalo como una pista de quién escribe, no como una medida exacta.

**Ver en qué archivos** enseña los nombres. Windows pide permiso de administrador y abre una copia del programa sin ventana, que solo mira en qué archivos escribe cada programa. No ve su contenido, no abre ninguno y no guarda nada.

![Lista de archivos en los que se escribe, inventados](docs/quien-escribe-archivos.png)

- Elige un programa en **Programas** y pasa a **Archivos** para ver solo los suyos. **Ver todos** los enseña otra vez.
- Cuenta desde que das el permiso, no lo de antes. Sigue mirando aunque cambies de pestaña, hasta que pulsas **Dejar de ver archivos** o cierras la ventana.
- «(sin nombre)» es lo que Windows no identifica. Los archivos que un programa abre directamente en la memoria no salen.

### La pestaña Actualizaciones

![Pestaña Actualizaciones con datos inventados](docs/actualizaciones.png)

**Actualizaciones** dice qué le falta por instalar a Windows, qué se puede esperar de cada actualización y si queda algo por reiniciar. No busca en internet, no descarga y no instala: enseña lo que Windows encontró en su última búsqueda, cuya fecha aparece arriba. Para buscar de nuevo o instalar, pulsa **Abrir Windows Update**.

**¿Es obligatoria?** dice qué pasa si no haces nada:

- **Sí:** Microsoft la marca como obligatoria. Son pocas, casi siempre piezas del propio Windows Update.
- **Se instala sola:** no lleva esa marca, pero Windows la instala sin que la elijas, salvo que hayas pausado las actualizaciones. Aquí están casi todas, también las de seguridad.
- **No: es opcional:** solo se instala si tú la eliges.
- **No consta:** en las ya instaladas, cuando Windows no guarda el dato.

Windows no dice si una actualización es estable, solo de qué tipo es:

| ¿Es estable? | Tipo | Qué significa |
|---|---|---|
| **Versión final** | De seguridad | Publicada para todos. Conviene no retrasarla |
| **Versión final** | Normal o Antivirus | Publicada para todos |
| **Mejor esperar** | Opcional o preliminar | Windows no la instala si tú no la eliges. Las de fin de mes adelantan lo que llega a todos el mes siguiente |
| **No: es de prueba** | Beta | Microsoft la marca como versión de prueba |

Una versión final también puede tener fallos. Elige una y pulsa **Abrir la página de KB…** para leer qué cambia y sus problemas conocidos, o **Problemas conocidos de Windows** para ver el estado de cada versión. Son páginas de Microsoft y se abren en tu navegador.

Debajo están las ya instaladas y las que fallaron, con su código y qué significa si Microsoft lo explica. Sirve para saber si un problema empezó justo después de una actualización. Las definiciones del antivirus y las aplicaciones de la Tienda son casi todo el historial: solo salen si marcas la casilla o si fallaron. Los controladores están en **Componentes**.

### La pestaña Antivirus

![Pestaña Antivirus con cuatro excepciones inventadas](docs/antivirus.png)

**Antivirus** gestiona las excepciones de Microsoft Defender: las carpetas y los archivos que deja de vigilar. Sirve cuando bloquea por error un programa del que te fías. Solo funciona con Microsoft Defender; las de otro antivirus se gestionan en ese programa.

- **Ver excepciones:** Windows no las enseña sin permiso de administrador, y lo pide cada vez. La columna **Conviene saber** señala las que abarcan mucho, las que están en sitios delicados y las que ya no se encuentran. Una que no hayas puesto tú merece una comprobación: algunos virus añaden la suya para esconderse.
- **Añadir una:** elige una carpeta o un archivo y pulsa **Añadir excepción**. Después del permiso de Windows, un cuadro enseña la ruta exacta y pide que la confirmes. Una carpeta incluye todo lo que tiene dentro y lo que se guarde después: si basta con un archivo, elige el archivo.
- **Subida:** los KB por segundo que puede enviar a internet; 1024 es 1 MB. Windows solo frena las conexiones que el programa abra con el tope ya puesto: las que ya tenía siguen igual hasta que se cierren. Un navegador, que reparte su trabajo entre varios procesos, podría pasarse si envían varios a la vez.
- **Aviso:** los minutos al día. Solo cuenta el tiempo con su ventana delante, y vuelve a cero a medianoche. Al llegar, sale un aviso en la esquina de la pantalla y se repite cada 30 minutos de uso; **No avisar más hoy** lo calla hasta mañana. No cierra ni frena el programa. Con un juego a pantalla completa puede que no se vea, y en algunas aplicaciones de la Tienda no cuenta. Los minutos de hoy, solo de los programas con aviso, se guardan en `%LOCALAPPDATA%\WinMessages\Cuotas`; los de otro día se borran al volver a usar Cuotas.
- **Quitar una:** elígela en la lista y pulsa **Quitar excepción**. Se puede quitar cualquiera, no solo las añadidas aquí.

No se pueden añadir unidades enteras, la carpeta de Windows, las de descargas, las temporales, las muy amplias (como Documentos o toda una carpeta de usuario), rutas con comodines ni carpetas de otros equipos. El programa no apaga Defender ni cambia sus demás ajustes. En un equipo de empresa, quien lo administra puede impedir los cambios u ocultar la lista.

### La pestaña Perfiles

![Pestaña Perfiles con tres planes de energía inventados](docs/perfiles.png)

**Perfiles** enseña los planes de energía de Windows, explica cada ajuste y permite aplicar un perfil. También activa o desactiva los ahorros de la tarjeta de red. Tus planes no se modifican nunca.

- **Tus planes:** una columna por plan, con el activo primero y en negrita lo que cambia en los demás. En un portátil puedes elegir entre los valores de enchufado y los de batería. Elige una fila para ver qué hace ese ajuste.
- **Aplicar un perfil:** elige **Silencioso**, **Equilibrado**, **Juego** o uno tuyo. La tabla dice qué cambiaría y qué supone. **Aplicar perfil** enseña la lista de cambios y pide que la confirmes; después crea un plan aparte, como «WinMessages: Juego», copia del que uses, y lo pone en marcha.
- **Deshacer:** **Volver al plan anterior** pone en marcha el tuyo, y **Quitar el plan de WinMessages** borra el creado. Si vas a dejar de usar el programa, quítalo antes: si no, el plan se queda en Windows.
- **Perfiles tuyos:** un archivo de texto por perfil en la carpeta `perfiles`, al lado del programa, al estilo de `tuned` en Linux. `PERFILES.txt`, en esa carpeta, trae un ejemplo y todos los ajustes:

```
[perfil]
nombre = Lectura
[procesador]
maximo = 70
[pantalla]
apagar = 5 min
```

Son nueve ajustes: el mínimo y el máximo del procesador, su preferencia entre rapidez y ahorro, cuándo se apagan el disco y la pantalla, cuándo se suspende el equipo y el ahorro de PCI Express, de USB y de la wifi. El tiempo de apagado es uno para todas las pantallas. En un portátil, un perfil solo cambia los valores de enchufado. El **Modo de energía** de Configuración de Windows puede cambiar algún valor por encima del plan. Para usar otro plan, ve a las Opciones de energía de Windows (`powercfg.cpl`).

![Lo que cambiaría el perfil Juego en un plan inventado](docs/perfiles-aplicar.png)

**Tarjeta de red** enseña los ahorros de energía de cada tarjeta, si están activados y qué hace cada uno. Pueden venir bien para gastar menos, pero algunos equipos van mejor sin ellos, por ejemplo si la conexión se corta a ratos.

![Ahorros de una tarjeta de red inventada](docs/tarjeta-de-red.png)

- **Cambiar uno:** elígelo y pulsa **Activar ahorro** o **Desactivar ahorro**. El programa pregunta antes y Windows pide permiso de administrador. La conexión puede cortarse unos segundos: termina antes las descargas, las llamadas y las partidas.
- **Deshacer:** **Volver al valor anterior** recupera el que había antes del primer cambio, que se guarda en tu carpeta de usuario y sale en **Antes del cambio**. Hazlo antes de borrar el programa: los cambios se quedan en Windows.
- **Qué sale:** solo los ahorros que ofrece el controlador de cada tarjeta y que WinMessages conoce. Los comunes a todas las marcas los explica Microsoft; los del fabricante salen con el nombre que él les da. **Windows puede apagar la tarjeta** es la casilla del Administrador de dispositivos; no sale si tu tarjeta no la tiene.

### La pestaña Cuotas

![Pestaña Cuotas con ocho programas inventados, dos de ellos con cuota](docs/cuotas.png)

**Cuotas** pone un tope a lo que puede usar un programa abierto, por ejemplo para que una copia de seguridad o una conversión de vídeo no frenen lo demás. También puede avisarte cuando lleves un rato con él. No lo cierra nunca y no necesita permisos de administrador.

- **Poner una:** elige el programa, escribe uno o varios valores y pulsa **Poner cuota**. Vale para todos sus procesos, también para los que abra después.
- **Procesador:** es un porcentaje de todo el equipo. Debajo pone a cuántos núcleos equivale: en un equipo de 16, el 25 % son 4. El programa irá más lento.
- **Memoria:** cuenta la **memoria pedida**, que suele ser mayor que la RAM que ocupa. Al llegar al tope, Windows no le da más: el programa puede fallar o cerrarse, y se perdería lo que no esté guardado. No se admite un tope menor de lo que ya ha pedido. Si tienes dudas, limita solo el procesador.
- **Quitar una:** **Quitar cuota** o **Quitar todas**. Al cerrar la ventana se quitan todas; minimizada, siguen puestas.
- **Guardarlas:** con **Guardar cuotas**, se ponen solas cada vez que abres el programa, también con la ventana cerrada y al volver a entrar en Windows. Para eso WinMessages crea una tarea programada y sigue en marcha sin ventana. La lista queda en `%LOCALAPPDATA%\WinMessages\Cuotas`: las rutas de los programas, sus topes y sus avisos. **Dejar de guardar cuotas** quita la tarea y los topes, y conserva la lista por si las activas otra vez. Los dos botones preguntan antes.
- **Si el programa ya ha pedido más memoria** que su tope guardado, ese tope espera a que baje o a que lo abras de nuevo, para que no falle.

Con las cuotas guardadas activadas, pulsa **Dejar de guardar cuotas** antes de cambiar WinMessages por otra versión, moverlo o borrarlo: Windows no deja sustituir un programa en marcha.

No la uses con juegos que lleven un sistema antitrampas: podría tomarla como una manipulación. No salen los programas de Windows, los que tienen permisos de administrador ni los antivirus. Tampoco se puede limitar la descarga de internet, porque Windows no lo permite sin instalar un controlador. Si WinMessages se cierra a la fuerza, el tope puede quedarse puesto: acaba al cerrar el programa limitado y volver a abrirlo.

### La pestaña Procesos

![Pestaña Procesos con datos inventados: 264 procesos terminados de un mismo programa y un juego que no responde](docs/procesos.png)

**Procesos** enseña lo que el Administrador de tareas no muestra: los procesos que ya han terminado, pero que Windows conserva porque otro programa no los suelta. Equivalen a los *defunct* o zombis de Linux. También dice qué programas no responden o están suspendidos. Solo mira: no cierra nada.

- **Terminados que siguen ahí:** una fila por programa, con cuántos hay, desde cuándo y su código de salida. Unas decenas son normales. A partir de 200 de un mismo programa se avisa, porque quien los retiene seguramente tiene un fallo; es un límite orientativo.
- **Quién los retiene:** el programa que hay que cerrar para que desaparezcan. Solo se sabe si es uno de los tuyos. Lo más habitual es que sea un servicio de Windows, y entonces sale **no se puede saber**. Como administrador no se mira.
- **Parados o sin responder:** los que tienen la ventana bloqueada, los que están suspendidos y los que se han quedado a medio cerrar. Que una aplicación de la Tienda esté suspendida es normal.

Un proceso terminado no se puede cerrar, ni en Linux ni en Windows: desaparece cuando lo suelta quien lo retiene, o al reiniciar. Un programa que no se acaba de cerrar por culpa de un controlador puede no salir en ninguna de las dos listas.

## La línea de comandos

```powershell
.\winmessages.exe
```

Sin opciones muestra las últimas 24 horas de System y Application, con lo más reciente abajo:

```
dic 27 10:15:02  EQUIPO  Disk[153]  WARN  Se reintentó la operación de E/S en el disco 0.
dic 27 10:16:40  EQUIPO  MiServicio[1000]  ERROR  El servicio no pudo iniciarse.
```

Cada línea lleva fecha, equipo, proveedor con el ID del evento, severidad y mensaje. Para refrescar los datos, vuelve a ejecutar el comando.

### Ejemplos

```powershell
# Avisos y errores de la última semana, juntando los repetidos
.\winmessages.exe --since 7d --level error,warn --group

# Qué pasó en una franja concreta
.\winmessages.exe --since "2026-12-26 09:00" --until "2026-12-26 14:00"

# Un evento concreto, o un texto
.\winmessages.exe --since 30d --provider Disk --id 153
.\winmessages.exe --since 7d --search "tiempo de espera"

# Instalación de actualizaciones y componentes de Windows
.\winmessages.exe --since 7d --channel CBS,DISM --level error,warn

# Errores de la semana, con su explicación
.\winmessages.exe --since 7d --level error --group --explain

# Lo mismo, guardado en un archivo de texto
.\winmessages.exe --since 7d --level error --group --explain --output informe.txt

# Todo menos un proveedor y un evento concreto
.\winmessages.exe --hide "Microsoft-Windows-DistributedCOM,Service Control Manager[7036]"

# Guardar en un CSV para Excel
.\winmessages.exe --since 7d --output eventos.csv
```

Con `--group`, cada línea indica cuántas veces aparece el evento, la primera y la última vez, y el mensaje más reciente:

```
    12x  dic 26 08:01:10 → dic 27 10:15:02  EQUIPO  System  Disk[153]  WARN  Se reintentó la operación…
```

### Opciones

| Opción | Qué hace |
|---|---|
| `--since`, `--until` | Rango: duración hacia atrás (`30m`, `24h`, `7d`) o fecha (`2026-12-26`, `"2026-12-26 10:15"`). Una fecha sin hora son las 00:00 |
| `--level` | `crit`, `error`, `warn`, `info`, `debug` |
| `--channel` | Registros que se leen. Por defecto, System y Application. `CBS` y `DISM` leen esos archivos de texto |
| `--provider`, `--id` | Nombre exacto del proveedor y número de evento, hasta 20 valores cada uno |
| `--hide` | Oculta un ID (`10016`), un proveedor (`Disk`) o solo un evento, escrito como en la lista (`"Service Control Manager[7036]"`). Gana a los demás filtros |
| `--search` | Texto que debe contener el mensaje, sin distinguir mayúsculas |
| `--group` | Junta los eventos repetidos |
| `--explain` | Añade al final qué significan los eventos conocidos y qué comprobar. Con `--output` se guardan en el archivo. No sirve con `--follow` ni CSV |
| `--output` | Guarda el resultado en un archivo. No reemplaza uno existente salvo con `--force` |
| `--format` | `text` o `csv`. Por defecto, CSV si el archivo acaba en `.csv` |
| `--separator` | Separador del CSV. Por defecto, el regional de Windows, que es el que espera Excel |
| `--follow` | Opcional: se queda mostrando los eventos nuevos hasta pulsar Ctrl+C. No sirve con `--until`, `--group`, `--output`, CBS ni DISM |
| `--lang` | Idioma de los textos: `es`, `en` o uno que hayas [añadido](#idiomas). Por defecto, el de Windows si está y, si no, inglés |
| `--verify` | Comprueba con su firma que nadie ha [cambiado el programa](#comprobar-que-es-auténtico) u otra copia, si añades su carpeta o su ZIP. Solo se combina con `--lang` |
| `--help`, `--version` | Ayuda y versión |

Separa varios valores con comas, sin espacios: `--level error,warn`. Entre opciones distintas deben cumplirse todas.

Los eventos salen por la salida estándar y los avisos por la de error. El código de salida es 0 si todo va bien y 1 si hay un error o no se puede leer ningún registro.

Si pasas la salida a otro comando o a un archivo con `>`, se usa la codificación de tu consola, para que PowerShell lea bien las tildes. Los signos que esa codificación no tenga salen como `?`. Para conservarlos todos, usa `--output`, que guarda en UTF-8.

### CBS y DISM

Windows no guarda todo en sus registros de eventos. Los detalles de las actualizaciones van a `CBS.log`, y los del mantenimiento de la imagen de Windows, a `dism.log`. El programa los lee como dos canales más, `CBS` y `DISM`, sin ser administrador. Sus líneas no tienen ID ni XML, así que `--id` las excluye. No se leen los archivos antiguos `CbsPersist`.

### Explicaciones

El programa trae explicaciones de 51 eventos habituales: qué significan, si conviene revisarlos y qué comprobar. Están escritas a partir de la documentación de Microsoft, cuya dirección aparece en cada una, y funcionan sin conexión. Son una orientación general, no un diagnóstico de tu equipo.

Para los demás eventos, la pestaña **Explicación** permite consultar lo que se dice en internet. **Nada de eso está verificado: puede no ser válido para tu equipo.** No descargues "reparadores" ni apliques una solución sin entenderla.

- **Consultar en foros.** Al pulsar el botón, busca una respuesta que trate de ese evento en Super User y Server Fault. Muchos eventos no la tienen. La respuesta se muestra como texto sin formato: el programa no abre páginas web ni ejecuta nada de lo que recibe. No necesita clave; el servicio admite unas 300 peticiones al día y cada consulta gasta una o dos.
- **Buscar este evento en internet.** Abre tu navegador con una búsqueda en Google, donde puede salir también su respuesta generada por IA. En la ventana de administrador copia el enlace. En la consola, `--explain` escribe la dirección de cada búsqueda.

Solo se envían el nombre del proveedor y el ID, nunca el mensaje. Los eventos de CBS y DISM quedan fuera, porque no llevan ID. En la ventana de administrador y en la consola el programa no se conecta.

### Idiomas

La ventana y la consola están en español y en inglés. Se abren en el idioma de Windows o, si no está, en inglés, y la elección no se guarda. Los mensajes de los eventos no cambian: los escribe Windows en su idioma.

Se puede añadir otro idioma sin compilar. En el ZIP, la carpeta `idiomas` de al lado del programa contiene:

- `en.json`, la plantilla: cópiala con el código de tu idioma como nombre, por ejemplo `fr.json` o `pt-BR.json`, y traduce la parte derecha de cada línea.
- `TRANSLATE.txt`, las instrucciones, con lo que hay que conservar en cada texto.

Después vuelve a abrir el programa y elígelo en **Idioma / Language** o, en la consola, con `--lang fr`. Si no tienes el ZIP, crea la carpeta y toma los dos archivos del código: [`src/WinMessages.Core/en.json`](src/WinMessages.Core/en.json) y [`docs/TRANSLATE.txt`](docs/TRANSLATE.txt).

Lo que falte por traducir, o una línea que pierda un hueco, sale en inglés. Un archivo dañado se ignora con un aviso. Como administrador solo valen el español y el inglés, y las preguntas que confirman un cambio salen siempre en uno de los dos. No se admiten idiomas que se escriben de derecha a izquierda.

## Comprobar que es auténtico

![Comprobación de un ZIP: auténtico y sin cambios](docs/comprobar.png)

Cada ZIP lleva `FIRMA.txt`, con la huella SHA-256 de todos sus archivos y la firma del autor. Si alguien cambia un archivo o la lista, la comprobación lo descubre, porque solo el autor puede firmar.

- **En la ventana:** pulsa **Comprobar programa…**, abajo. Comprueba el que estás usando; con **Comprobar un ZIP…** y **Comprobar una carpeta…** miras otra copia, sin extraerla ni abrirla.
- **En la consola:** `winmessages --verify` o `winmessages --verify WinMessages-3.47.0-64bits.zip`. El código de salida es 0 solo si todo está bien.

Al recibir una versión nueva, comprueba su ZIP con la copia que ya tenías **antes de abrirla**. Un programa cambiado podría decir que él mismo está bien. Por eso, la primera copia tiene que venir de alguien de quien te fíes.

También avisa si junto al programa hay otros programas o bibliotecas, que Windows podría cargar al abrirlo. Las versiones anteriores a la 3.35.0 no llevan firma. Esto no quita la advertencia de Windows: para eso hace falta una firma de pago.

### Buscar una versión nueva

![Cuadro que dice que hay una versión nueva y cómo cambiarla](docs/version-nueva.png)

Pulsa **Buscar versión nueva**, abajo. El programa pregunta a GitHub cuál es la última publicada y la compara con la tuya. Si hay una más nueva, **Abrir la página de descarga** la abre en tu navegador y el cuadro explica cómo cambiarla.

- Solo consulta al pulsar el botón: ni al abrirse ni cada cierto tiempo.
- No descarga ni instala nada, y no envía datos tuyos ni qué versión tienes. GitHub ve tu dirección de internet, como cualquier página que visitas.
- Si no puede consultarlo, lo dice: nunca da por hecho que tienes la última.
- No funciona en la ventana de administrador, ni está en la consola.
- Las versiones anteriores a la 3.47.0 no tienen el botón.

## Permisos y privacidad

- **Solo lee los registros y los volcados.** Nunca los modifica ni los borra. Solo guarda datos en tu equipo si exportas o si activas el registro, que anota el consumo, los programas y las temperaturas. Si eliges una carpeta de la red para copiarlo, se conecta a ella; la contraseña, si hace falta, la pide Windows. Solo borra las carpetas que confirmas en la pestaña **Disco**. Solo cambia el cortafuegos o las excepciones del antivirus, aplica un perfil de energía, cambia un ahorro de la tarjeta de red o pone un tope a un programa abierto, si lo confirmas; anota cuál era tu plan anterior y el valor anterior de cada ahorro y, si las activas, la lista de cuotas guardadas. Si pones un aviso de tiempo, mira qué programa está delante, nunca el contenido de la ventana, y anota los minutos de hoy. Solo se conecta a internet si pulsas **Consultar en foros** o si haces una prueba de red o una medida de latencia. A los foros les envía el proveedor y el ID; ven también tu dirección IP, como cualquier página web. Los enlaces se abren en tu navegador, solo al pulsarlos. Las pruebas de red envían paquetes con un contenido fijo, sin datos tuyos, al equipo que escribes; la de ruta pregunta además a tu servidor DNS el nombre de cada salto. La medida de latencia envía un ping por segundo a tu router, al equipo de internet y al servidor que escribas, solo entre **Empezar** y **Parar**. En la ventana de administrador están desactivadas. Solo guarda el archivo que tú exportes, nunca dentro de la carpeta de Windows.
- **Ver procesos en directo** abre una copia del programa con permisos, sin ventana, que cuenta los bytes de cada proceso con el seguimiento de Windows. No ve el contenido, no cambia ajustes y no guarda ni envía nada. Mira las direcciones solo para descartar el tráfico interno del equipo, y no las muestra. La ventana sigue sin permisos.
- **Ver en qué archivos**, en Disco, abre otra copia igual, que mira el nombre de los archivos en los que se escribe y cuántos bytes. No ve su contenido y no guarda ni envía nada.
- **El registro Security** guarda los inicios de sesión y otros eventos de seguridad, y solo se lee como administrador. En la ventana, marca **Security** en **Incluir también**, actualiza y pulsa **Abrir como administrador**: se abre otra ventana con los mismos filtros. En la consola, abre PowerShell como administrador y usa `--channel Security`. Para ver los intentos fallidos, añade `--level warn`. El programa nunca pide esos permisos por su cuenta.
- **Revisa las exportaciones antes de compartirlas:** los eventos pueden contener nombres de usuario, equipos y rutas. Los de Security, además, direcciones de red.

## Límites

- Lee solo el equipo donde se ejecuta.
- Windows no da severidad a los eventos de Security. Los intentos fallidos, como un inicio de sesión rechazado (ID 4625), salen como `WARN`; el resto, casi siempre como `INFO`, también algunos que conviene mirar: el borrado del registro (1102), una cuenta bloqueada (4740) o una cuenta creada (4720).
- Como administrador no se puede exportar a carpetas de red.
- Al abrirse, la ventana copia algunos componentes en `%TEMP%\.net\WinMessages.App`. Cada versión deja ahí unos 8 MB, que no se borran solos: con el programa cerrado puedes borrar esa carpeta.
- Los mensajes salen en el idioma de Windows. Si Windows no puede generar uno, se muestra "(sin mensaje)" con los datos del evento.
- Los rangos largos tardan más: en el equipo de desarrollo, alrededor de 1 s para 7 días, 2,4 s para 30 y unos 6 s para un registro completo de 57.000 eventos. En la consola, con `--group` y sin `--search`, bajan a 0,8 s para 30 días y 1,4 s para el registro completo.

## Compilar

Con el SDK de .NET 10:

```powershell
dotnet test
dotnet publish src/WinMessages.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
dotnet publish src/WinMessages.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

Los dos programas quedan en la carpeta `publish`. `tools/New-Release.ps1` firma los de 64 y 32 bits y crea los ZIP; hace falta la clave del autor.

Cómo se mantiene, cada cuánto se revisa y hasta cuándo: [`MANTENIMIENTO.md`](docs/MANTENIMIENTO.md). Qué ha cambiado en cada versión: [`CAMBIOS.md`](docs/CAMBIOS.md).

## Licencia

WinMessages es gratuito y de código abierto, con la [licencia MIT](LICENSE) y sin garantía. Los `.exe` llevan dentro .NET y otras partes de Microsoft y de terceros, con sus propias licencias: están en [`LICENCIAS.txt`](docs/LICENCIAS.txt), que va también en cada ZIP. No es un producto de Microsoft ni tiene relación con esa empresa.
