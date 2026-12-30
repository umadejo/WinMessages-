WINMESSAGES

Shows the Windows event logs in a single list that is easy to read and filter.
It doesn't change or delete anything in the logs.

WHAT YOU NEED
  - Windows 10 (1809 or later) or 11. There is one ZIP for 64-bit Windows and
    another for 32-bit. To find out which is yours, look at System type in
    Settings > System > About.
  - The 32-bit version can't say who uses the cache.
  - Nothing to install, and no need to be an administrator.

HOW TO USE IT
  1. Extract the whole ZIP into a new folder, for example in Documents. Better
     not in Downloads, where other files can slip in.
  2. Open WinMessages.App.exe.

  Guide-WinMessages.pdf explains everything step by step, with pictures and
  without technical words.

  winmessages.exe reads the events from the command line. To see its options,
  open PowerShell in that folder and type:

      .\winmessages.exe --help

LANGUAGE
  Both programs open in Spanish if Windows is in Spanish, and in English
  otherwise. In the window you change it at the bottom right, in
  Idioma / Language. On the command line, by adding --lang en or --lang es.
  To add another language, read idiomas\TRANSLATE.txt.
  The messages of the events are written by Windows, in its own language.

THE NETWORK TAB
  Shows the settings and status of this computer's network, with a notice if
  something is out of the ordinary. Connections shows which program uses each
  port. Devices, who is connected to your network, by wifi or by cable; it only
  searches when you click the button. In Tests you can run a ping, see the route
  to another computer or check its ports; it only sends when you click Run.
  Usage shows live how much is being downloaded and uploaded, and how much
  belongs to each process. Without permission, the processes change once a
  minute; to see them every second, click Show live processes and accept the
  Windows prompt. It also shows the usage of the last 7 days.
  In Latency you can check whether the lag in a game comes from your network:
  click Start, play and click Stop. It sends one ping per second to your router
  and to 1.1.1.1 (Cloudflare), and doesn't save the measurements.
  In Firewall you can create rules to block or allow ports, and turn the
  Windows firewall on or off. It always asks first and needs administrator
  permission.

THE COMPONENTS TAB
  Lists the devices in which Windows flags a problem, with what it means and
  what to check. It changes nothing in them.
  Drivers shows whether Windows Update offers a newer one, and has buttons to
  go to the maker's official page. It downloads and installs nothing.

THE DUMPS TAB
  Gathers the .dmp files Windows saves with each blue screen or program crash,
  and explains the error. Nothing to install. Some can only be read as
  administrator: the tab tells you. A .dmp may contain personal data: don't
  share it with just anyone.

THE RESOURCES TAB
  Shows live one bar for each processor core and others for the memory, and
  says which programs use the most. Seeing who uses the cache needs
  administrator permission; it reads once and changes nothing. For the chart of
  the last 7 days you have to click Turn on recording. Turn off recording
  removes it.

THE TEMPERATURES TAB
  Shows the current, average, maximum and minimum temperature of the graphics
  card and the disks. It uses the same recording as Resources for the last 7
  days. The processor, memory and motherboard don't appear: Windows doesn't give
  their temperature without installing a driver, and this program installs none.

DISK, INSIDE THE RECORDINGS TAB
  In Recordings, the Disk tab has three sections: History, Who is writing now
  and Space by folder.
  Space by folder says which folders and files take up the most space. It can
  move a folder to the Recycle Bin or delete it for good: it always asks first,
  and doesn't let you delete those of Windows or of installed programs. Read
  the question carefully: what is deleted permanently can't be recovered.
  Who is writing now shows, live, which programs write to the disk and read from
  it. It is a guide: Windows counts what they ask for, not what gets there.
  See which files shows the names too: Windows asks for administrator
  permission. Their contents aren't seen and nothing is saved.

THE UPDATES TAB
  Says which Windows updates are missing, which are mandatory, which
  install by themselves and which are optional, whether they are final versions,
  previews or tests, and the latest ones installed. It doesn't search, download
  or install anything: that is done in Windows Update, which opens with a button.

THE RECORDINGS TAB
  Saves what the computer was doing every second, so that you can look at it
  later in charts and zoom into any stretch. It also says which program did the
  most of each thing and when: processor, memory, paging, disk and network.
  Click Turn on recording to start. While it is on, WinMessages keeps running
  without a window and uses very little. It saves one compressed file per day, about 7 MB, for 30 days, in:
    %LOCALAPPDATA%\WinMessages\Registros
  You can also copy them to another folder, a NAS or a shared folder. Test
  folder checks whether it works and says what fails. If it asks for a
  password, you type it in the Windows box: WinMessages doesn't see it or save
  it. Files from another computer are shown with Open file. They include the
  name of the computer and of its programs.

THE ANTIVIRUS TAB
  Shows, adds and removes the exclusions of Microsoft Defender: what it stops
  watching. It asks for administrator permission every time and asks you before
  changing anything. It doesn't turn the antivirus off. Add one only if you
  trust the program it blocks. It doesn't work with another antivirus.

THE PROFILES TAB
  Shows the Windows power plans, explains each setting and compares them with
  three profiles: Quiet, Balanced and Gaming. Apply profile creates a separate
  plan and puts it to work, after asking you; yours are not changed. Go back to
  the previous plan undoes it. Before deleting the program, click Remove the
  WinMessages plan. To create your own profiles, read perfiles\PERFILES.txt.

  Network card shows its power savings and turns them on or off one at a time.
  It asks first and needs administrator permission. The connection may be cut
  for a few seconds. Go back to the previous value undoes it.

THE QUOTAS TAB
  Puts a processor, memory or internet upload limit on the open program you
  choose, or tells you when you have been using it for a while. It always asks
  first. It never closes it. Remove quota undoes it, and closing the window
  removes them all. With a memory limit, the program may fail when it reaches
  it: save your work first. Don't use it on games with an anti-cheat system.
  With Save quotas they are set by themselves each time you open the program.
  For this, and for the notices, WinMessages keeps running without a window
  until you click Stop saving quotas. The list is kept in
  %LOCALAPPDATA%\WinMessages\Cuotas.

THE PROCESSES TAB
  Shows processes that have already ended, but that another program hasn't let
  go of, like the defunct ones on Linux, and programs that don't respond. It
  only looks: it closes nothing. A few dozen ended processes are normal.

TO CHANGE TO A NEW VERSION
  If recording is on, first click Turn off recording. If you saved quotas, click
  Stop saving quotas. Then close the program: Windows doesn't allow replacing
  one that is running. Replace the files and turn on again what you had. What
  was recorded and the list of quotas are kept.

CHECKING THAT IT IS AUTHENTIC
  FIRMA.txt carries the author's signature. Don't change or delete it. Click
  Check program, at the bottom of the window, to find out whether any file has
  changed. If you receive a new version, check its ZIP from the copy you
  already had, before opening it. On the command line:

      .\winmessages.exe --verify "C:\path\to\the\file.zip"

IF WINDOWS SHOWS A WARNING
  The program has no paid signature, so Windows may say that it protected your PC. If you
  trust whoever sent it to you, click "More info" and "Run anyway". If the
  computer has Smart App Control turned on, or belongs to a company that
  restricts it, it may be blocked without giving you that choice.

INTERNET CONNECTION
  The program doesn't connect on its own. In the Explanation tab you can ask
  two forums with a button: it sends them the provider name and the event
  number, never the message. The answer is shown as text and is not verified.
  The search link opens in your browser.

  Look for a new version, at the bottom of the window, asks GitHub which is the
  latest version published. It sends none of your data and downloads nothing.

  Network tests send packets to the computer you type, with none of your data.
  The route test also asks your DNS server for the name of each hop.
  Find devices sends a ping to each address on your network and asks your DNS
  for the name of each one. Do it only on your own network or with permission.

  If you choose a network folder for the recordings, it connects to it to test
  it, copy them and read them.

BEFORE SHARING AN EXPORT
  Events may contain names of users, computers and paths. Check the file before
  sending it.

TO REMOVE IT
  If you applied a profile, first click Remove the WinMessages plan, in Profiles.
  If you changed a network card saving, click Go back to the previous value.
  If you saved quotas, first click Stop saving quotas; the list is deleted with
  the folder %LOCALAPPDATA%\WinMessages\Cuotas.
  If you turned on recording, first click Turn off recording and Delete history
  in Resources, and Delete recordings in Recordings. Then close the program and
  delete the folder. Recordings copied to another folder are for you to delete.

  When it opens, the window copies some Windows libraries to your user's
  temporary folder, and each version leaves about 8 MB. With the program closed,
  you can delete this folder (it is created again if needed):
    %TEMP%\.net\WinMessages.App

  If an unexpected close leaves anything else behind, it is in that same
  temporary folder, in folders whose name starts with WinMessages-.

LICENCE
  The program is free, under the MIT licence and with no warranty. LICENCIAS.txt
  has its text and the notices for the parts by Microsoft and other authors that
  are inside. If you share the program, send the whole ZIP.
