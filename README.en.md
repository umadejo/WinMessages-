# WinMessages

[Español](README.md) · **English**

Shows the Windows event logs in a single timeline, in the style of `/var/log/messages` on Linux. You take a snapshot, read the result and, if you want new data, take another one. The window also shows the state of the network, devices with problems and other details of the computer. There are two programs, which read the same events:

| Program | What for |
|---|---|
| `WinMessages.App.exe` | Window with filters, the detail of each event and expandable groups |
| `winmessages.exe` | Command line, for quick queries and scripts |

The examples and pictures on this page use made-up events.

If you have no technical knowledge, start with the [guide for everyone](docs/Guide-WinMessages.pdf).

## Getting started

Copy the program you prefer anywhere and run it. Nothing needs to be installed, not even .NET, and you don't need to be an administrator. It needs Windows 10 (1809 or later) or 11.

There are two versions, with the same functions except where noted:

| File | For |
|---|---|
| `WinMessages-VERSION-64bits.zip` | 64-bit Windows, almost any current one |
| `WinMessages-VERSION-32bits.zip` | 32-bit Windows 10 |

To find out which one you need, look at **System type** in Settings > System > About. The 32-bit one can't say who uses the cache and uses 2 GB of memory at most. It also works on 64-bit Windows, but the window tells you that the other one suits you better.

The programs don't carry a paid signature, so Windows may show a warning the first time. They do carry WinMessages' own signature, which lets you [check that nobody has changed them](#checking-that-it-is-authentic).

To take it to another computer, copy the ZIP that suits it: it contains both programs, the instructions and the guide for everyone in English and Spanish, and the template for adding [other languages](#languages).

## The window

![WinMessages window with grouped events and the detail of one of them](docs/en/ventana.png)

When it opens it shows the last 24 hours of the System and Application logs, most recent first.

- **Refresh:** click **Refresh** or press F5. Filters are applied at that moment, not while you type. Esc cancels the reading.
- **Filter by date:** type in **From** and **To**, or click the calendar next to them, and then **Refresh**. You can add the time, as in `2026-12-27 10:15`. If To only has the day, that whole day is included. To remove the dates, choose another range.
- **If there are no results:** the list says so and tells you which filters were active.
- **See an event:** choose it and its full message appears below, with an explanation if it is a known event, its data and the original XML.
- **Read more logs:** in **Also include** you can tick Security, CBS, DISM, Devices and Wifi. They are read when you refresh. The wifi ones carry the names of the networks.
- **Group repeated:** puts equal events together and says how many times they appear. Expand a group with its arrow, by double-clicking or with the right and left keys.
- **Hide what gets in the way:** right-click an event and choose **Hide this event** or **Hide this provider**. It is added to the **Hide** field, where you can change or delete it; then refresh. It isn't saved when you close the window.
- **Sort:** click a column header. Not available while groups are on.
- **Export:** saves the whole snapshot as CSV or text, grouped if the box is ticked.
- **Change the language:** at the bottom right, in **Idioma / Language**. The window opens again in the same place, with your filters, and reads the data again. The program starts in the language of Windows. More in [Languages](#languages).
- **Change the theme:** at the bottom right, choose **Light**, **Dark** or **Same as Windows**, which is the default. Your choice lasts until you close the window.

![The same window with the dark theme](docs/en/ventana-oscura.png)

### The Network tab

![Network tab with two notices](docs/en/red.png)

Shows the settings and status of this computer's network. It is read when you open it and each time you click **Refresh network**; the column on the right says what has changed since the previous reading.

- **Details:** IP, mask, gateway, DNS, DHCP, physical address, speed, maximum size (MTU) and jumbo frames of each connected adapter.
- **Packets:** sent, received, with errors and discarded. TCP packets sent again are for the whole computer and give an idea of how many are lost; they don't say where.
- **Worth checking:** warns you if something is out of the ordinary, such as a restricted TCP window, many errors or a packet size that doesn't add up. The limits are only a guide. This tab changes nothing.

Reading the status sends nothing to the network. **Copy** includes your addresses: check it before sharing it. The command line doesn't have this feature.

#### Connections

![Connections with the program that uses each port](docs/en/conexiones.png)

**Connections** lists each port in use with the program that holds it, like `netstat -ano` but with names. It is read when you open it and when you click **Refresh connections**, and you don't need to be an administrator.

- **Open ports** are those waiting for someone to connect; **Active connections**, the TCP ones that have another end.
- **Search** accepts a program, a service, an IP or a status. If you type a number, it looks for that exact port or PID.
- **When you choose a row** you see where the program is, what the status means and whether the port accepts connections from other computers or only from this one.
- For `svchost.exe`, the Windows services inside it are listed.

Several programs can share a port: all of them appear. The use shown next to the port, such as HTTPS, is the usual one, not a check. For UDP the remote computer isn't shown, although `netstat` does give it in some cases. Windows doesn't give the path of some system programs unless you are an administrator. **Copy** takes what the list shows: check it before sharing it.

#### Devices

![Devices on a made-up network](docs/en/dispositivos.png)

**Devices** lists who is connected to your network. It searches for nothing until you click **Find devices**; on a normal home network it takes a few seconds and, on the largest ones, about 20. You can cancel it.

- **Wifi and cable appear together.** Only the router knows who uses which: look at its settings page. Those on the guest wifi usually don't appear.
- **The list may not be complete.** A device that is asleep or off doesn't answer. If a phone is missing, turn on its screen and search again.
- **“Connected, doesn't answer ping”** is normal for phones and computers with a firewall.
- **“Private MAC”** means the device made up its physical address. This is usual in phones and doesn't point to an intruder.
- **No name:** the network doesn't give it. Compare the MAC with the one in the settings of your devices.

It sends a ping to each address of your private network, up to 1,024, and asks your DNS for the name of each device it finds; if your DNS doesn't know it, Windows may ask the device itself. The pings don't leave your network and no ports are tried. Use it only on your own network or with permission: at a company it may set off an alarm. It isn't available as administrator. **Copy** includes the addresses and names: check it before sharing it.

#### Tests

![Route test, with each hop explained](docs/en/pruebas.png)

In **Tests**, choose one, type the computer and click **Run**. If you don't type another one, it suggests your gateway.

| Test | What it tells you |
|---|---|
| **Ping** | How many packets are lost and how long the answer takes |
| **Route (traceroute)** | Which computers the packets go through, what each one does and how far they get, like `tracert` |
| **Maximum size** | The largest packet that arrives without being split. Useful for checking jumbo frames |
| **TCP ports** | Whether each port on the other computer is open, closed or doesn't answer |
| **UDP ports** | Whether it answers or refuses. Silence proves nothing: it may be open or blocked |
| **Detailed connection (TCP)** | Connects to a port and explains each step, like `nc -vvv ip port` |

The fields only accept what can be tested: 1 to 20 packets, ports from 1 to 65535 (20 at most) and normal names or IPs, without symbols or other alphabets. If something isn't accepted, it isn't typed and the reason appears below.

Each test goes to a single computer, with at most 20 packets or 20 ports, and can be cancelled. Test only your own computers or those you have permission to check. It can't tell whether a port on your router is open from the internet: that has to be checked from outside.

In the route, each hop is a computer the packet goes through. It is normal for one not to answer: if another appears later, it does let packets through. If the last ones stay silent, the test says which was the last to answer, but it can't tell a break from a destination that doesn't answer ping. It looks for up to 19 hops and can take about 15 seconds.

Next to the IP is the name of the computer, if it has one. It often hints at the operator or the city, but its owner writes it and it may not be accurate. To find it, the program asks your DNS server about the address of each hop that answers.

The detailed connection shows the code Windows gives, what netcat would write, what it means and what to check. It also shows the service's greeting, if there is one: the other computer writes it and it may not be true. The most common results:

| Windows | netcat on Linux | What it means |
|---|---|---|
| Connection open | `open`, `succeeded` | Something is listening on that port and accepts connections |
| 10061 | `Connection refused` (111) | The computer answers, but nothing is listening on that port |
| 10060 | `Connection timed out` (110) | Nobody answers: a firewall, a computer that is off or a different IP |
| 10065 | `No route to host` (113) | There is no path to that computer |
| 10051 | `Network is unreachable` (101) | Your computer doesn't know how to reach that network |
| 10054 | `Connection reset by peer` (104) | The other end cuts the connection |
| 10013 | `Permission denied` (13) | Something blocks it on your computer, such as the firewall |
| 11001 | `Name or service not known` | That name doesn't exist |
| Closed without data | Ends by itself (EOF) | The service accepts the connection and closes it without saying anything |

#### Firewall

![Firewall with two made-up rules](docs/en/cortafuegos.png)

**Firewall** changes Windows settings. Everything is confirmed first and Windows asks for administrator permission for each change; the window itself stays without permissions.

- **Open ports:** the list at the top says which program holds each port, how many connections there are now and whether one of your rules affects it. Those marked **Only for this computer** don't need a rule. For UDP there is no way to know whether it is in use.
- **Create a rule:** choose whether it blocks or allows, the protocol, the ports, the program and who it affects, and click **Create rule**. If you choose a port from the list at the top, its details are filled in for you.
- **From Connections:** choose an open port and click **Block port** or **Allow port**. The confirmation shows the complete rule. Blocking affects every computer, and allowing only those on your network; for anything else, create it in Firewall.
- **Enable, disable or delete:** only for rules created here. Those from Windows and other programs are not touched.
- **Turn the firewall off or on:** changes the three Windows networks at once: private, public and company. While it is off, other computers can try to connect to any open port, and it stays off even if you restart. As long as the program sees it off, there is a notice at the top.

Rules are inbound: they decide who can connect to this computer, not what goes out of it, and they don't open ports on the router. If one rule allows and another blocks, the blocking one wins. Blocking some ports stops parts of Windows from working, such as 445 and shared folders: the confirmation warns you in the known cases. With another firewall or antivirus, or on a company computer, the changes may have no effect.

#### Usage

![Network usage with made-up programs](docs/en/uso.png)

**Usage** shows live how much is being downloaded and uploaded, second by second, and which processes use the network. The percentage is each process's share of everything this computer moves over the network at that moment.

- **Show live processes** shows the processes second by second. Windows asks for administrator permission each time, because it only gives this data that way. It measures until you click **Stop measuring processes** or close the window, even if you switch tabs.
- **Without that permission** the chart works the same, but the list takes a minute or two to appear and changes once a minute.
- **Contracted download:** type the speed you pay for to know how much of your connection is in use. Otherwise it is compared with the speed of the cable or wifi, which is what Windows knows. It isn't saved.
- Choose a process to see its share in blue, or click the chart to see who was using the network then. **Show the whole period** clears the choice. While the mouse is over the list, the rows don't move.
- **Last 24 hours** and **Last 7 days** show what Windows has already recorded: there is nothing to turn on.
- **(rest: headers and traffic with no process)** is not a program: it is the difference between what goes through the cable or wifi and what Windows assigns to each process. It includes packet headers, pings, messages between devices on your network and virtual machines. It is normally small during a download; with the network almost idle it can have a high percentage. It only appears in **Now**.
- What other devices at home use isn't shown.

#### Latency

![Latency with a made-up measurement](docs/en/latencia.png)

**Latency** helps you find out whether the lag in a game comes from your network. Click **Start**, play as usual and click **Stop** when you have noticed it. You can minimize the window: it keeps measuring.

Every second it asks your router and a computer on the internet how long they take to answer. If you know the address of the game server, you can add it. A lag spike is an answer that gets lost or takes much longer than usual on your connection, and the conclusion depends on who was failing:

| What fails | What it points to |
|---|---|
| Your router too | Your wifi, the cable or the router itself |
| Your router is fine, the internet isn't | Your provider, or a saturated connection. The list says which programs were using it then |
| Only the game server | The server, or the path to it |
| Nothing | Your connection doesn't seem to be the cause: look at the game server or the PC itself, in **Resources** and **Temperatures** |

To know which program was using the network in the second of the spike, and not just in that minute, also click **Show live processes** before playing.

What it can't tell you:

- It doesn't measure the delay of the game, but that of the connection. Many game servers don't answer these tests.
- A router that is sometimes slow to answer is not a fault if the internet is fine: it is mentioned, but doesn't count.
- If another device at home fills the connection, you will see the lag, but not which device it is.

It sends one small ping per second to each computer, with none of your data and for 3 hours at most. The internet computer is `1.1.1.1`, from Cloudflare, and can be changed. The measurements are not saved: use **Copy** before closing the window.

### The Components tab

![Components tab with three made-up devices](docs/en/componentes.png)

Lists the devices in which Windows flags a problem right now, like Device Manager, with what the code means and what to check. Faults come first; one that was disabled by hand appears as “This is not a fault”. Click **Refresh components** to read again. The program changes nothing in the devices.

**Not every failure appears here.** A component that fails now and then may have no flag and leave only an event: in **Events**, look for warnings and errors from `Display` or the graphics driver, `disk` or `WHEA-Logger`. If it leaves no event, like a game that runs slowly or a picture with defects, the program can't see it.

#### Drivers

![Drivers with a newer one in Windows Update](docs/en/controladores.png)

**Drivers** compares the ones you have with those offered by Windows Update, and takes you to the official page for the rest. It downloads and installs nothing, and doesn't connect to the internet: it reads what Windows found in its last search, whose date appears at the bottom.

- **There is a newer one:** it is installed from Windows Update. **Open Windows Update** takes you to that screen.
- **Windows offers no other:** this doesn't mean you have the latest, because Windows is usually behind the maker, especially for graphics cards. To be sure, compare the version with the one on their page.
- **Open official page** takes you to the maker of the chosen component, in your browser. If it isn't known, to the one of the computer or motherboard.
- **… support** takes you to the maker of the computer or the motherboard. On a laptop it is usually the best choice.
- For NVIDIA cards it also gives the number used on their website, for example 621.47.

An old date doesn't mean the driver is old: Intel, for example, deliberately uses 1968 on some. Microsoft's are updated with Windows and only appear if you tick the box. As administrator, no pages are opened.

### The Dumps tab

![Dumps tab with five made-up dumps](docs/en/volcados.png)

When there is a blue screen, or sometimes when a program closes by itself, Windows saves a dump: a `.dmp` file with what was going on. **Dumps** gathers them and explains them, without WinDbg, without installing anything and without internet.

- **The list** says when it was, what failed, the error code and in which module. A module is a program, a library or a driver.
- **Summary** explains the error, what to check and which modules were on the stack, which is the chain of calls at the moment of the failure.
- **Modules** is the list of those that were loaded, with their version if the dump includes it.
- **Open another file…** is for a dump in any folder, even from another computer.

It looks in the folders where Windows leaves them, including the one you have set for blue screens. Some can only be read as administrator: if there are any, a notice appears with the **Open as administrator** button.

The module where it fails isn't always to blame, and the program doesn't assume so. It doesn't show function names either, which needs a debugger. From large system memory dumps (`MEMORY.DMP`) it only takes the error, without modules, and it doesn't read those from 32-bit Windows. Dumps are never changed, copied or deleted. A `.dmp` may contain personal data that was in memory: don't share it with just anyone.

### The Resources tab

![Resources tab live, with made-up data: one bar per core, the memory and the programs](docs/en/recursos-ahora.png)

![Who uses the cache, with made-up data: files per program and the one using the most](docs/en/recursos-cache.png)

![Resources tab with a made-up week and one program highlighted](docs/en/recursos.png)

**Resources** says which programs use the most processor and memory. The processes of the same program are added together, and the percentage is of the whole processor.

- **Now** shows live horizontal bars, in the style of `nmon`, updated every 2 seconds:
  - **Processor:** one bar per logical core, from 0 to 100. In blue, what programs use (User); in orange, Windows and the drivers (System). The arrow marks the maximum since you opened the tab, and **Reset maximums** clears it.
  - **RAM:** in green and always in view, one bar for what is in use, another for the cache, which Windows frees as soon as it is needed, and another for what is free. The fourth, **Paged to disk**, is what Windows has moved from RAM to the paging file, measured against the size of that file. It is what is stored, not what is moving: there may be hundreds of MB that nobody asks for, and those don't slow the computer down. What is in use and the paging also carry the arrow for the maximum.
  - **Now reading from the disk what is not in RAM:** in purple, the 5 programs doing it the most and how many times per second. This is what slows the computer down when there isn't enough memory. Opening a program also counts, because Windows loads it from the disk: it matters if it goes on while the RAM is almost full. In a narrow window it is below the cores.
  - The **Paging reads** column of the list adds up those reads since you opened the tab. Windows doesn't say how much each program has inside the paging file, only the total.
  - **See who uses the cache…** replaces the list of programs with another that breaks down the cache. Windows asks for administrator permission, because without it only the total is available; a copy of the program without a window reads once and closes. It doesn't empty the cache, save anything or read the contents of your files: only which they are and how much they take up. Almost all of it is usually files read recently, grouped by the folder of the program they belong to; Windows doesn't record who read them. Having a large cache is good: it speeds up the computer and frees itself.
  - When you switch tab or period, or minimize the window, it stops reading.
  - The list of programs below is not live: it is measured for one second when you open the tab and each time you click **Refresh resources**.
- **Last 24 hours** and **Last 7 days** show the chart and the average of each program. Choose one in the list and its line appears in blue over the one for the whole computer.
- **Click a point on the chart** to see who was using resources at that moment. With the keyboard, move with the arrows. **Show the whole period** clears it.

Windows doesn't keep this history, so you have to turn it on with **Turn on recording**. From then on, and only while you are signed in, the program keeps running without a window. Here you see one note every 5 minutes, with the ones using the most; the detail, second by second, is in [Recordings](#the-recordings-tab). The chart starts empty and is complete after a week.

- The notes stay on your computer, in `%LOCALAPPDATA%\WinMessages\Recursos`: the time, the names of the programs, how much they used and the temperatures. They take up about 2 MB, and anything older than 7 days is deleted as new notes are taken.
- **Turn off recording** removes the scheduled task and keeps the notes. **Delete history** deletes the notes. Both ask first.
- To move the program to another folder, click **Turn off recording** first, because it keeps running. Then turn it on again.
- Gaps in the chart are times when the computer was off or asleep. A program's line breaks when it wasn't among those using the most.

### The Temperatures tab

![Temperatures tab with made-up components and values](docs/en/temperaturas.png)

**Temperatures** shows the current, average, maximum and minimum of the graphics card and the disks, with the limit set by their maker, if given. When a component is less than 10 degrees from its limit, the **Status** column says so. The **Type** column says which one is the graphics card and which ones are disks.

- **While you are looking at the tab** it is read every 5 seconds. When you switch tab or minimize the window, it stops reading.
- **Choose the period:** since you opened the tab, the last 24 hours or the last 7 days. The last two need the recording.
- **Choose a component** and its chart appears below. With the mouse or the arrows you can see each reading.

The recording is the same as in **Resources**: **Turn on recording** notes the usage and the temperatures at the same time. Here you see one note every 5 minutes: a short rise between two isn't captured, but it is in **Recordings**, which saves it every 5 seconds. **Delete history** deletes this history and the one in Resources, not the detailed recordings.

**The processor, memory and motherboard don't appear.** Windows doesn't give their real temperature without installing a driver, and this program installs none. Some graphics cards and disks don't give it either.

### The Recordings tab

![Recordings tab with a made-up day: processor, memory, disk and network, and the programs of that stretch](docs/en/registros.png)

![Cores tab in Recordings: a small chart for each of the 28 cores, over 10 minutes](docs/en/registros-detalle.png)

![Paging tab in Recordings with made-up data: what was read from disk into RAM and written from RAM to disk, and below it which programs needed to read](docs/en/registros-paginacion.png)

![Disk tab in Recordings with made-up data: what was read and written, and below it how much each program asked for and when it did the most](docs/en/registros-disco.png)

**Recordings** saves what the computer was doing every second, so that you can examine it later, in the style of `nmon`. It is off until you click **Turn on recording**, in **Recording and folder**.

It records the processor and each core, the RAM, the paging, the disk, the network and every program. The temperatures, every 5 seconds. You can also choose one sample every 5 seconds, every 10 or every minute.

**The tabs:** **Summary** brings together the charts you tick. The others give all the room to a single item, with its measures shown separately: **Processor (CPU)**, **Cores**, **RAM**, **Paging**, **Disk**, **Network** and **Temperatures**. The day, the stretch and the chosen moment are kept when you change tabs, so that you can compare the same peak.

**To look at them:**

- Choose a day, or **Open file…** to see one from another computer.
- The filled area is the average, and the thin line, the maximum. That way a one-second peak can be seen even when you look at the whole day.
- **Drag over a chart** to zoom into that stretch. Also with **Zoom in**, **Zoom out** and the ◀ ▶ arrows, or with Ctrl and the mouse wheel.
- **1 minute, 10 minutes, 1 hour** and **6 hours** show that length around what you are viewing. Up close, each sample has a dot: with one per second, that is the most detail there is.
- The list below says which programs were working in the stretch shown. **Click a point** and it shows only that second. Choose a program and its line appears in blue.
- **The list changes with the tab.** It says who did the most of that and when their peak was: the processor, the memory and how much it has grown, the paging reads, what was asked of the disk or the network. **Go to its peak** shows that moment. The **Summary** names the biggest user of each.
- **Move the mouse over a chart** and the note also gives the three programs that were doing the most at that moment.
- **Hide programs** removes that list and leaves more height for the charts.
- In **Cores** there is one chart per core, all from 0 to 100%. Click one, or choose it from the list, to enlarge it. In **Summary** they appear as one row per core: the more color, the more it was working.
- **Copy** gives the averages, the maximums and the programs of what is shown.

**What is known and what isn't:**

- **Paging** separates what was read from disk into RAM from what was written from RAM to disk. For what was read, it is known which program needed it. What is written is taken out by Windows itself to make room, and it doesn't say which program it belonged to.
- **Disk:** the charts are what the disk moves, and the list, what each program asks for, which can add up to more.
- **Network:** Windows gives the use of each program by the minute, not by the second.
- **Cores** and **Temperatures:** Windows doesn't say which program uses each core or which one heats each part. The list shows who was using the processor.
- Days recorded before version 3.46.0 don't say who was using the disk or the network.

**Where it is saved:**

- In `%LOCALAPPDATA%\WinMessages\Registros`, one compressed file per day. It takes up about 7 MB a day, and 30 days are kept. Inside there is text with tabs: it can also be opened with 7-Zip.
- **Use this folder** also copies them to another folder, another disk, a NAS or a Windows shared folder, such as `\\NAS\recordings`. They are copied every hour, into a subfolder with the name of the computer, and finished days end up only there. If the other computer is turned off, recording continues here and the copy is retried.
- **Test folder** checks step by step whether the computer is found, whether it shares files, whether the folder can be entered, written to and read from, and how many days fit. It says which step fails and what to check.
- If it asks for a password, click **Open folder** and type it in the Windows box, selecting **Remember my credentials**. WinMessages doesn't see it or save it.

**While it is on**, WinMessages keeps running without a window: it uses about 3% of one processor core and about 65 MB of memory. To replace the program with another version, click **Turn off recording** first: Windows doesn't allow replacing a program in use.

The recordings include the name of the computer and of your programs. They don't include window titles, files or web pages.

### Disk, inside Recordings

The **Disk** tab is in **Recordings** and has three sections: **History**, with what was recorded; **Who is writing now**, live, and **Space by folder**. The last two don't need recording to be on.

#### Space by folder

![Space by folder section with a made-up folder](docs/en/disco.png)

**Space by folder** says which folders and files take up the most space. Choose a drive and click **Analyze**, or **Analyze a folder…**. It doesn't open any file: it only adds up sizes.

- **The map** has one rectangle for each thing in the folder, as large as the space it takes up. One click chooses it and two go into the folder. **Up** goes back.
- **The list** shows the contents of the folder, the largest folders or the largest files, at any depth. It skips folders that are almost entirely another one inside.
- **Open in File Explorer** shows the chosen item in its place, without opening it.

To free up space, choose a folder. Both buttons ask first, with the path, the size and the number of files it has at that moment:

- **Move to the Recycle Bin…** lets you get it back. The space is freed when you empty the Recycle Bin. If it doesn't fit there, it tells you and deletes nothing.
- **Delete permanently…** can't be undone.

Only folders are deleted, and not all of them: those of Windows, installed programs, whole drives, those of other users and the main ones of your user, such as Documents or Desktop, are excluded, although the ones inside them are allowed. Links to other folders are not followed. As administrator nothing is deleted.

The total may differ from the one in Windows: some folders are only visible to an administrator, and some Windows files are counted more than once. What OneDrive has only in the cloud isn't counted.

#### Who is writing now

![Who is writing now section with made-up programs](docs/en/quien-escribe.png)

**Who is writing now** says, second by second, which programs write to the disk and read from it. It asks for no permission, only measures while you are looking at it and saves nothing.

- **The chart** shows in gray what the disk really writes and reads over the last 5 minutes. When you choose a program in the list, its part appears in blue. Click a moment to see who was writing in that second, and **Show all** to go back.
- **Asks to write** is the average of the last 3 seconds, with its share of what all programs ask for. **Total asked to write** counts from when you opened the section, and **Set the totals to zero** starts again.

**The programs can add up to more than the disk.** Windows keeps in memory part of what they send to be saved, and also counts what programs pass to each other. On the other hand, it doesn't count files that a program opens directly in memory. Take it as a hint of who is writing, not as an exact measure.

**See which files** shows the names. Windows asks for administrator permission and opens a copy of the program without a window, which only looks at which files each program writes to. It doesn't see their contents, open any of them or save anything.

![List of files being written to, made up](docs/en/quien-escribe-archivos.png)

- Choose a program in **Programs** and switch to **Files** to see only its files. **Show all** shows them all again.
- It counts from the moment you give permission, not before. It keeps watching even if you change tabs, until you click **Stop watching files** or close the window.
- “(unnamed)” is what Windows doesn't identify. Files that a program opens directly in memory don't appear.

### The Updates tab

![Updates tab with made-up data](docs/en/actualizaciones.png)

**Updates** says what Windows still has to install, what to expect from each update and whether a restart is pending. It doesn't search the internet, download or install: it shows what Windows found in its last search, whose date appears at the top. To search again or install, click **Open Windows Update**.

**Is it mandatory?** says what happens if you do nothing:

- **Yes:** Microsoft marks it as mandatory. There are few, almost always parts of Windows Update itself.
- **Installs by itself:** it isn't marked that way, but Windows installs it without you choosing it, unless you have paused updates. Almost all of them are here, including the security ones.
- **No: it is optional:** it is only installed if you choose it.
- **Not recorded:** for the ones already installed, when Windows doesn't keep that information.

Windows doesn't say whether an update is stable, only what type it is:

| Is it stable? | Type | What it means |
|---|---|---|
| **Final version** | Security | Released to everyone. Better not to put it off |
| **Final version** | Normal or Antivirus | Released to everyone |
| **Better to wait** | Optional or preview | Windows doesn't install it unless you choose it. Those at the end of the month bring forward what everyone gets the next month |
| **No: it is a test version** | Beta | Microsoft marks it as a test version |

A final version can have faults too. Choose one and click **Open the page of KB…** to read what it changes and its known issues, or **Known issues in Windows** to see the state of each version. They are Microsoft pages and open in your browser.

Below are the ones already installed and those that failed, with their code and what it means if Microsoft explains it. It helps you find out whether a problem started right after an update. Antivirus definitions and Store apps are almost the whole history: they only appear if you tick the box or if they failed. Drivers are in **Components**.

### The Antivirus tab

![Antivirus tab with four made-up exclusions](docs/en/antivirus.png)

**Antivirus** manages the exclusions of Microsoft Defender: the folders and files it stops watching. It is useful when Defender wrongly blocks a program you trust. It only works with Microsoft Defender; those of another antivirus are managed in that program.

- **Show exclusions:** Windows doesn't show them without administrator permission, and asks for it every time. The **Worth knowing** column points out those that cover a lot, those in sensitive places and those that can no longer be found. One you didn't add yourself is worth checking: some viruses add their own to hide.
- **Add one:** choose a folder or a file and click **Add exclusion**. After the Windows permission, a box shows the exact path and asks you to confirm it. A folder includes everything inside it and whatever is saved there later: if one file is enough, choose the file.
- **Upload:** the KB per second it can send to the internet; 1024 is 1 MB. Windows only slows down the connections the program opens with the limit already set: the ones it already had stay the same until they are closed. A browser, which splits its work among several processes, could go over if several send at once.
- **Notice:** the minutes per day. It only counts the time with its window in front, and starts again at midnight. When it is reached, a notice appears in the corner of the screen and is repeated every 30 minutes of use; **No more notices today** silences it until tomorrow. It doesn't close or slow down the program. With a full-screen game you may not see it, and it doesn't count in some Store apps. Today's minutes, only for programs with a notice, are kept in `%LOCALAPPDATA%\WinMessages\Cuotas`; those from another day are deleted the next time you use Quotas.
- **Remove one:** choose it in the list and click **Remove exclusion**. Any of them can be removed, not only those added here.

You can't add whole drives, the Windows folder, downloads or temporary folders, very broad ones (such as Documents or a whole user folder), paths with wildcards or folders on other computers. The program doesn't turn Defender off or change its other settings. On a company computer, whoever manages it can prevent the changes or hide the list.

### The Profiles tab

![Profiles tab with three made-up power plans](docs/en/perfiles.png)

**Profiles** shows the Windows power plans, explains each setting and lets you apply a profile. It also turns the network card's power savings on or off. Your plans are never changed.

- **Your plans:** one column per plan, with the active one first and what is different in the others in bold. On a laptop you can choose between the plugged-in and the battery values. Choose a row to see what that setting does.
- **Apply a profile:** choose **Quiet**, **Balanced**, **Gaming** or one of your own. The table says what it would change and what that means. **Apply profile** shows the list of changes and asks you to confirm it; then it creates a separate plan, such as “WinMessages: Gaming”, copied from the one you use, and puts it to work.
- **Undo:** **Go back to the previous plan** puts yours to work, and **Remove the WinMessages plan** deletes the one created. If you are going to stop using the program, remove it first: otherwise the plan stays in Windows.
- **Your own profiles:** one text file per profile in the `perfiles` folder, next to the program, in the style of `tuned` on Linux. `PERFILES.txt`, in that folder, has an example and all the settings:

```
[profile]
name = Reading
[processor]
maximum = 70
[screen]
turn-off = 5 min
```

There are nine settings: the processor minimum and maximum, its preference between speed and savings, when the disk and the screen turn off, when the computer goes to sleep, and PCI Express, USB and wifi power saving. The turn-off time is one for all screens. On a laptop, a profile only changes the plugged-in values. The **Power mode** in Windows Settings can override some values of the plan. To use another plan, go to the Windows Power Options (`powercfg.cpl`).

![What the Gaming profile would change in a made-up plan](docs/en/perfiles-aplicar.png)

**Network card** shows the power savings of each card, whether they are on and what each one does. They help to use less power, but some computers work better without them, for example if the connection drops now and then.

![Savings of a made-up network card](docs/en/tarjeta-de-red.png)

- **Change one:** choose it and click **Turn saving on** or **Turn saving off**. The program asks first and Windows asks for administrator permission. The connection may be cut for a few seconds: finish downloads, calls and games first.
- **Undo:** **Go back to the previous value** restores the one there was before the first change, which is kept in your user folder and appears under **Before the change**. Do it before deleting the program: the changes stay in Windows.
- **What appears:** only the savings that each card's driver offers and that WinMessages knows. Those common to all brands are explained by Microsoft; the manufacturer's own appear with the name it gives them. **Windows can turn off the card** is the Device Manager checkbox; it doesn't appear if your card doesn't have it.

### The Quotas tab

![Quotas tab with eight made-up programs, two of them with a quota](docs/en/cuotas.png)

**Quotas** puts a limit on what an open program can use, for example so that a backup or a video conversion doesn't slow down everything else. It can also tell you when you have been using it for a while. It never closes the program and needs no administrator permission.

- **Set one:** choose the program, type one or more values and click **Set quota**. It applies to all its processes, including those it opens later.
- **Processor:** it is a percentage of the whole computer. The text below says how many cores that is: on a computer with 16, 25% is 4. The program will run slower.
- **Memory:** it counts **requested memory**, which is usually more than the RAM in use. When the limit is reached, Windows gives it no more: the program may fail or close, and anything not saved would be lost. A limit below what it has already requested is not accepted. If in doubt, limit only the processor.
- **Remove one:** **Remove quota** or **Remove all**. Closing the window removes them all; when minimized, they stay on.
- **Save them:** with **Save quotas**, they are set by themselves each time you open the program, even with the window closed and after signing in to Windows again. For this, WinMessages creates a scheduled task and keeps running without a window. The list is kept in `%LOCALAPPDATA%\WinMessages\Cuotas`: the paths of the programs, their limits and their notices. **Stop saving quotas** removes the task and the limits, and keeps the list in case you turn them on again. Both buttons ask first.
- **If the program has already requested more memory** than its saved limit, that limit waits until it drops or until you open it again, so that it doesn't fail.

With saved quotas turned on, click **Stop saving quotas** before replacing WinMessages with another version, moving it or deleting it: Windows doesn't allow replacing a program that is running.

Don't use it with games that have an anti-cheat system: it could take it for tampering. Windows programs, those with administrator permissions and antivirus programs are not listed. Internet downloads can't be limited either, because Windows doesn't allow it without installing a driver. If WinMessages is forced to close, the limit may stay on: it ends when you close the limited program and open it again.

### The Processes tab

![Processes tab with made-up data: 264 ended processes of a single program and a game that doesn't respond](docs/en/procesos.png)

**Processes** shows what Task Manager doesn't: processes that have already ended, but that Windows keeps because another program hasn't let go of them. They are the equivalent of Linux *defunct* or zombie processes. It also says which programs are not responding or are suspended. It only looks: it closes nothing.

- **Ended but still there:** one row per program, with how many there are, since when and their exit code. A few dozen are normal. From 200 of the same program there is a warning, because whoever keeps them probably has a fault; it is an approximate limit.
- **Who keeps them:** the program you have to close to make them disappear. It is only known if it is one of yours. Most often it is a Windows service, and then it says **can't be known**. As administrator it is not checked.
- **Paused or not responding:** those with a frozen window, those that are suspended and those left half closed. It is normal for a Store app to be suspended.

An ended process can't be closed, on Linux or on Windows: it disappears when whoever keeps it lets go, or when you restart. A program that can't finish closing because of a driver may not appear in either list.

## The command line

```powershell
.\winmessages.exe
```

Without options it shows the last 24 hours of System and Application, most recent at the bottom:

```
Dec 27 10:15:02  COMPUTER  Disk[153]  WARN  The IO operation for Disk 0 was retried.
Dec 27 10:16:40  COMPUTER  MyService[1000]  ERROR  The service could not start.
```

Each line has the date, computer, provider with the event ID, severity and message. To refresh the data, run the command again.

### Examples

```powershell
# Warnings and errors from the last week, with repeated ones together
.\winmessages.exe --since 7d --level error,warn --group

# What happened in a given time span
.\winmessages.exe --since "2026-12-26 09:00" --until "2026-12-26 14:00"

# A particular event, or a text
.\winmessages.exe --since 30d --provider Disk --id 153
.\winmessages.exe --since 7d --search "timeout"

# Installation of updates and Windows components
.\winmessages.exe --since 7d --channel CBS,DISM --level error,warn

# Errors of the week, with their explanation
.\winmessages.exe --since 7d --level error --group --explain

# The same, saved to a text file
.\winmessages.exe --since 7d --level error --group --explain --output report.txt

# Everything except one provider and one particular event
.\winmessages.exe --hide "Microsoft-Windows-DistributedCOM,Service Control Manager[7036]"

# Save to a CSV for Excel
.\winmessages.exe --since 7d --output events.csv
```

With `--group`, each line says how many times the event appears, the first and last time, and the most recent message:

```
    12x  Dec 26 08:01:10 → Dec 27 10:15:02  COMPUTER  System  Disk[153]  WARN  The IO operation…
```

### Options

| Option | What it does |
|---|---|
| `--since`, `--until` | Range: a duration going back (`30m`, `24h`, `7d`) or a date (`2026-12-26`, `"2026-12-26 10:15"`). A date without a time is 00:00 |
| `--level` | `crit`, `error`, `warn`, `info`, `debug` |
| `--channel` | Logs to read. By default, System and Application. `CBS` and `DISM` read those text files |
| `--provider`, `--id` | Exact name of the provider and event number, up to 20 values each |
| `--hide` | Hides an ID (`10016`), a provider (`Disk`) or a single event, written as in the list (`"Service Control Manager[7036]"`). It wins over the other filters |
| `--search` | Text the message must contain, ignoring case |
| `--group` | Puts repeated events together |
| `--explain` | Adds at the end what the known events mean and what to check. With `--output` it is saved to the file. Not available with `--follow` or CSV |
| `--output` | Saves the result to a file. It doesn't replace an existing one unless you add `--force` |
| `--format` | `text` or `csv`. By default, CSV if the file ends in `.csv` |
| `--separator` | CSV separator. By default, the regional one from Windows, which is what Excel expects |
| `--follow` | Optional: keeps showing new events until you press Ctrl+C. Not available with `--until`, `--group`, `--output`, CBS or DISM |
| `--lang` | Language of the texts: `en`, `es` or one you have [added](#languages). By default, the one of Windows if available and, if not, English |
| `--verify` | Checks with its signature that nobody has [changed the program](#checking-that-it-is-authentic) or another copy, if you add its folder or its ZIP. It can only be combined with `--lang` |
| `--help`, `--version` | Help and version |

Separate several values with commas, without spaces: `--level error,warn`. Different options must all be met.

Events go to standard output and notices to standard error. The exit code is 0 if everything goes well and 1 if there is an error or no log can be read.

If you pipe the output to another command or to a file with `>`, the encoding of your console is used, so that PowerShell reads accents correctly. Characters that encoding doesn't have come out as `?`. To keep them all, use `--output`, which saves in UTF-8.

### CBS and DISM

Windows doesn't keep everything in its event logs. The details of updates go to `CBS.log`, and those of the maintenance of the Windows image, to `dism.log`. The program reads them as two more channels, `CBS` and `DISM`, without being an administrator. Their lines have no ID or XML, so `--id` leaves them out. The old `CbsPersist` files are not read.

### Explanations

The program comes with explanations for 51 common events: what they mean, whether they are worth checking and what to check. They are written from Microsoft's documentation, whose address appears in each one, and work without a connection. They are general guidance, not a diagnosis of your computer.

For other events, the **Explanation** tab lets you look up what is said on the internet. **None of that is verified: it may not apply to your computer.** Don't download "repair tools" or apply a solution you don't understand.

- **Ask the forums.** When you click the button, it looks for an answer about that event on Super User and Server Fault. Many events have none. The answer is shown as plain text: the program doesn't open web pages or run anything it receives. It needs no key; the service allows about 300 requests a day and each query uses one or two.
- **Search the internet for this event.** Opens your browser with a Google search, where its AI-generated answer may also appear. In the administrator window it copies the link. On the console, `--explain` writes the address of each search.

Only the provider name and the ID are sent, never the message. CBS and DISM events are left out, because they have no ID. In the administrator window and on the console the program doesn't connect.

### Languages

The window and the console are available in English and Spanish. They open in the language of Windows or, if it isn't available, in English, and your choice isn't saved. Event messages don't change: Windows writes them in its own language.

You can add another language without compiling. In the ZIP, the `idiomas` folder next to the program contains:

- `en.json`, the template: copy it with the code of your language as its name, such as `fr.json` or `pt-BR.json`, and translate the right-hand side of each line.
- `TRANSLATE.txt`, the instructions, with what has to be kept in each text.

Then open the program again and choose it in **Idioma / Language** or, on the console, with `--lang fr`. If you don't have the ZIP, create the folder and take both files from the source code: [`src/WinMessages.Core/en.json`](src/WinMessages.Core/en.json) and [`docs/TRANSLATE.txt`](docs/TRANSLATE.txt).

Anything left untranslated, or a line that loses one of its slots, appears in English. A damaged file is ignored with a notice. As administrator only English and Spanish are available, and the questions that confirm a change always appear in one of the two. Languages written from right to left are not supported.

## Checking that it is authentic

![Checking a ZIP: authentic and unchanged](docs/en/comprobar.png)

Each ZIP carries `FIRMA.txt`, with the SHA-256 hash of all its files and the author's signature. If someone changes a file or the list, the check finds out, because only the author can sign.

- **In the window:** click **Check program…**, at the bottom. It checks the one you are using; **Check a ZIP…** and **Check a folder…** look at another copy, without extracting or opening it.
- **On the console:** `winmessages --verify` or `winmessages --verify WinMessages-3.47.0-64bits.zip`. The exit code is 0 only if everything is right.

When you receive a new version, check its ZIP with the copy you already had **before opening it**. A changed program could say that it is fine itself. That is why the first copy has to come from someone you trust.

It also warns you if there are other programs or libraries next to the program, which Windows could load when opening it. Versions before 3.35.0 carry no signature. This doesn't remove the Windows warning: that takes a paid signature.

### Looking for a new version

![Box saying that there is a new version and how to replace it](docs/en/version-nueva.png)

Click **Look for a new version**, at the bottom. The program asks GitHub which is the latest one published and compares it with yours. If there is a newer one, **Open the download page** opens it in your browser and the box explains how to replace it.

- It only asks when you click the button: not when it opens, nor every so often.
- It downloads and installs nothing, and sends none of your data nor which version you have. GitHub sees your internet address, like any page you visit.
- If it can't find out, it says so: it never assumes that you have the latest one.
- It doesn't work in the administrator window, and isn't on the console.
- Versions before 3.47.0 don't have the button.

## Permissions and privacy

- **It only reads the logs and the dumps.** It never changes or deletes them. It only saves data on your computer if you export or if you turn on recording, which notes the usage, the programs and the temperatures. If you choose a network folder to copy it to, it connects to it; the password, if needed, is requested by Windows. It only deletes the folders you confirm in the **Disk** tab. It only changes the firewall or the antivirus exclusions, applies a power profile, changes a network card saving or puts a limit on an open program, if you confirm it; it notes which one was your previous plan and the previous value of each saving and, if you turn them on, the list of saved quotas. If you set a time notice, it looks at which program is in front, never at the contents of the window, and notes down today's minutes. It only connects to the internet if you click **Ask the forums** or if you run a network test or a latency measurement. It sends the forums the provider and the ID; they also see your IP address, like any web page. Links open in your browser, only when you click them. Network tests send packets with fixed content, with none of your data, to the computer you type; the route test also asks your DNS server for the name of each hop. The latency measurement sends one ping per second to your router, to the internet computer and to the server you type, only between **Start** and **Stop**. In the administrator window they are disabled. It only saves the file you export, never inside the Windows folder.
- **Show live processes** opens a copy of the program with permissions, without a window, which counts the bytes of each process with Windows tracing. It doesn't see the contents, change settings, or save or send anything. It looks at addresses only to leave out the computer's internal traffic, and doesn't show them. The window itself stays without permissions.
- **See which files**, in Disk, opens another copy like that one, which looks at the names of the files being written to and how many bytes. It doesn't see their contents, or save or send anything.
- **The Security log** holds sign-ins and other security events, and can only be read as administrator. In the window, tick **Security** in **Also include**, refresh and click **Open as administrator**: another window opens with the same filters. On the console, open PowerShell as administrator and use `--channel Security`. To see failed attempts, add `--level warn`. The program never asks for those permissions on its own.
- **Check exports before sharing them:** events may contain names of users, computers and paths. Those from Security, network addresses too.

## Limits

- It only reads the computer it runs on.
- Windows gives no severity to Security events. Failed attempts, such as a rejected sign-in (ID 4625), appear as `WARN`; the rest almost always as `INFO`, including some worth looking at: the log being cleared (1102), an account locked out (4740) or an account created (4720).
- As administrator you can't export to network folders.
- When it opens, the window copies some components to `%TEMP%\.net\WinMessages.App`. Each version leaves about 8 MB there, which are not deleted by themselves: with the program closed you can delete that folder.
- Messages appear in the language of Windows. If Windows can't produce one, "(no message)" is shown with the data of the event.
- Long ranges take longer: on the development computer, about 1 s for 7 days, 2.4 s for 30 and about 6 s for a full log of 57,000 events. On the console, with `--group` and without `--search`, it drops to 0.8 s for 30 days and 1.4 s for the full log.

## Building

With the .NET 10 SDK:

```powershell
dotnet test
dotnet publish src/WinMessages.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
dotnet publish src/WinMessages.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

Both programs end up in the `publish` folder. `tools/New-Release.ps1` signs the 64-bit and 32-bit ones and creates the ZIPs; it needs the author's key.

How it is maintained, how often it is reviewed and until when: [`MAINTENANCE.md`](docs/MAINTENANCE.md). What changed in each version: [`CHANGELOG.md`](docs/CHANGELOG.md).

## Licence

WinMessages is free and open source, under the [MIT licence](LICENSE) and with no warranty. The `.exe` files contain .NET and other parts from Microsoft and third parties, with their own licences: they are in [`LICENCIAS.txt`](docs/LICENCIAS.txt), which is also in each ZIP. It is not a Microsoft product and is not affiliated with Microsoft.
