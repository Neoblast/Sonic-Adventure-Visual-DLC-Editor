# SA1 DLC Editor 0.1

**English** | [Español](#español)

Visual editor for **Sonic Adventure (Dreamcast) DLC**. Made by **Neoblast** for **[dreamcast.es](https://dreamcast.es)**,
developed with the help of Claude (Anthropic).

Browse the game's maps in 3D with their textures, place, rotate and edit DLC objects, edit messages, sounds and
embedded assets, and export the `.VMS` + `.VMI` pair that a Dreamcast (or an emulator VMU) can use.

<img width="1905" height="1023" alt="SAEDIT2" src="https://github.com/user-attachments/assets/e0347e95-7aa6-45ea-a0f0-6db9b1e4bafe" />

## What it is
The old DLC tools show raw coordinates, which makes it hard to know where an object ends up. This editor shows the real map
and lets you click where an object goes. It reads and writes the same DLC files as the official ones, including the
encryption and checksum, and it can inject the DLC into a VMU image for testing.

## How it was made
* C# on .NET 8, [Avalonia 11](https://avaloniaui.net) for the interface, OpenGL (Silk.NET) for the 3D view, OpenAL for sound.
* The file formats (VMS/VMI, DLC, PRS, PVM/PVR, NJ Basic models, MLT/ADX audio, VMU, GDI/ISO9660) are independent
  implementations written from the public documentation of SA Tools and from the original DLC files.
* Structure: `SA1DLC.Core` (DLC, VMS/VMI, VMU, PRS), `SA1DLC.Formats` (game data, models, textures, audio, GDI),
  `SA1DLC.Rendering` (OpenGL scene, cameras, picking, gizmos), `SA1DLC.App` (windows and tools).

## Thanks
Special thanks to everyone in the SA modding community, to the **SA Tools** team (X-Hax) and all its contributors
(MainMemory, PkR, ItsEasyActually, jcorvinus, End-User-Person, michael-fadely, Sora-yx, Exant64, Shadowth117, jahorta,
kellsnc, calephelis, Sage-of-Mirrors, Justin113D, IsaacMarovitz, GibHaltmannKill, cypressru, Marswastakenwastaken,
SarahKirksey, VeritasDL, CrashOveride95, Dylan2Vert, SkyNinja, Sewer56, jhtyuchao and everyone else credited in SA Tools).
This tool would not have been possible without all the information shared by the community, SA Tools and the SA Tools
contributors. Thanks also to the X-Hax Discord, the SADX Modding Guide authors, Sonic Retro, the authors of the Sonic Adventure
Blender add-on, Sappharad and Darksecond (DLC decryption), and everyone who preserved and documented the original Dreamcast DLC.

## Licence
Free software under the **GNU General Public License v3.0 or later** (see `LICENSE`). Third-party notices:
`THIRD-PARTY-NOTICES.txt`. Fan-made, non-commercial tool, not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
No game data is included: you need your own copy of the game.

## How to build
Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Same commands on Windows, Linux and macOS.

    dotnet build SA1DLCEditor.sln -c Release
    dotnet run --project src/SA1DLC.App -c Release

Release folder for Windows (no .NET needed to run it):

    dotnet publish src/SA1DLC.App -c Release -r win-x64 --self-contained true -o publish/win-x64

On Linux install fontconfig, a GL driver and `libopenal`. The 3D view needs OpenGL 3.3.

<img width="1909" height="1024" alt="SAEDIT1" src="https://github.com/user-attachments/assets/58569740-8f2d-44c8-b2c8-56bf85e8bb60" />

## How to use
1. **First start:** choose your Sonic Adventure Dreamcast data: an extracted folder (`1ST_READ.BIN`, `SONICADV\...`) or the
   `.gdi` of your disc (any region; the files are extracted for you). The game version is detected automatically.
2. **File > New / Open:** `.sadlc` (project), `.vms` or `.vmi`. **Save** writes a project; **Export VMS + VMI** writes the
   files for the console, checks them and shows the size in VMU blocks (the status bar shows it live; the VMU has 200).
3. **Choose a map** in the left list and place objects: select an object type and click the map, or use the right-click menu.
   Move them with the gizmo or by dragging, rotate with **R** (rings, 15° steps with Shift), tick **Align to surface** to put them
   on walls and floors, **End** drops to the ground. **F12** shows all controls.
4. **Object tab:** type, texture, scale, rotation, flags (solid, sound, message, warp, collectible, timer, challenge), trigger radius.
   **Messages** (5 languages), **Sound** (play the DLC sounds and the game's), **Assets** (textures, model, game models) and
   **DLC** (title, number, characters, region lock, icon).
5. **DLC number:** the file on the VMU is `SONICADV_nnn`. Numbers below 200 are Japan-only (the game shows only Japanese text).
   Use 200 or more (the originals use 5xx).
6. **Tools menu:** *VMU manager* (list, delete, inject into a Flycast `.bin`), *write a 130-emblem save*, *Game models*, *Run in
   Flycast*. Writing to a VMU makes a backup first and is refused while Flycast is running.

Challenges: a **Challenge** object starts the timer (ID = seconds / 10), **Collectible** objects are numbered 1..N and a
**Timer** object (ID = N) counts them.

---

# Español

Editor visual de **DLC de Sonic Adventure (Dreamcast)**. Hecho por **Neoblast** para **[dreamcast.es](https://dreamcast.es)**,
desarrollado con la ayuda de Claude (Anthropic).

Permite ver los mapas del juego en 3D con sus texturas, colocar, rotar y editar los objetos del DLC, editar mensajes, sonidos y
recursos incluidos, y exportar el par `.VMS` + `.VMI` que puede usar una Dreamcast (o la VMU de un emulador).

## Qué es
Las herramientas antiguas de DLC muestran coordenadas sin más, y es difícil saber dónde queda un objeto. Este editor muestra el
mapa real y deja hacer clic donde va cada objeto. Lee y escribe los mismos archivos que los DLC oficiales, con su cifrado y
su checksum, y puede inyectar el DLC en una imagen de VMU para probarlo.

## Cómo está hecho
* C# sobre .NET 8, [Avalonia 11](https://avaloniaui.net) para la interfaz, OpenGL (Silk.NET) para la vista 3D y OpenAL para el sonido.
* Los formatos (VMS/VMI, DLC, PRS, PVM/PVR, modelos NJ Basic, audio MLT/ADX, VMU, GDI/ISO9660) son implementaciones
  independientes, escritas a partir de la documentación pública de SA Tools y de los DLC originales.
* Estructura: `SA1DLC.Core` (DLC, VMS/VMI, VMU, PRS), `SA1DLC.Formats` (datos del juego, modelos, texturas, audio, GDI),
  `SA1DLC.Rendering` (escena OpenGL, cámaras, selección, gizmos), `SA1DLC.App` (ventanas y herramientas).

## Agradecimientos
Agradecimientos especiales a todos los de la comunidad de modding de SA, al equipo de **SA Tools** (X-Hax) y a todos sus
colaboradores (MainMemory, PkR, ItsEasyActually, jcorvinus, End-User-Person, michael-fadely, Sora-yx, Exant64, Shadowth117,
jahorta, kellsnc, calephelis, Sage-of-Mirrors, Justin113D, IsaacMarovitz, GibHaltmannKill, cypressru, Marswastakenwastaken,
SarahKirksey, VeritasDL, CrashOveride95, Dylan2Vert, SkyNinja, Sewer56, jhtyuchao y todos los que aparecen en los créditos de
SA Tools). Esta herramienta no habría sido posible sin toda la información de la comunidad, SA Tools y los colaboradores de
SA Tools. Gracias también al Discord de X-Hax, a los autores de la SADX Modding Guide, a Sonic Retro, a los autores del add-on de
Sonic Adventure para Blender, a Sappharad y Darksecond (descifrado de DLC) y a todos los que han preservado y documentado los
DLC originales de Dreamcast.

## Licencia
Software libre bajo la **GNU General Public License v3.0 o posterior** (ver `LICENSE`). Avisos de terceros:
`THIRD-PARTY-NOTICES.txt`. Herramienta hecha por fans, sin ánimo de lucro y sin relación con SEGA. Sonic Adventure es marca de
SEGA. No incluye datos del juego: necesitas tu propia copia.

## Cómo compilarla
Requiere el [SDK de .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0). Los mismos comandos sirven en Windows, Linux y macOS.

    dotnet build SA1DLCEditor.sln -c Release
    dotnet run --project src/SA1DLC.App -c Release

Carpeta de release para Windows (no hace falta instalar .NET para ejecutarla):

    dotnet publish src/SA1DLC.App -c Release -r win-x64 --self-contained true -o publish/win-x64

En Linux instala fontconfig, un driver GL y `libopenal`. La vista 3D necesita OpenGL 3.3.

## Cómo usarla
1. **Primer arranque:** elige tus datos de Sonic Adventure Dreamcast: una carpeta ya extraída (`1ST_READ.BIN`, `SONICADV\...`) o el
   `.gdi` de tu disco (cualquier región; los archivos se extraen solos). La versión del juego se detecta automáticamente.
2. **Archivo > Nuevo / Abrir:** `.sadlc` (proyecto), `.vms` o `.vmi`. **Guardar** escribe un proyecto; **Exportar VMS + VMI** escribe los
   archivos para la consola, los comprueba y muestra el tamaño en bloques de VMU (la barra de estado lo muestra en vivo; la VMU tiene 200).
3. **Elige un mapa** en la lista de la izquierda y coloca objetos: elige el tipo y haz clic en el mapa, o usa el menú del clic derecho.
   Muévelos con el gizmo o arrastrándolos, rótalos con **R** (anillos, de 15° en 15° con Mayús), marca **Alinear a superficie** para
   ponerlos en paredes y suelos, y **Fin** los baja al suelo. **F12** muestra todos los controles.
4. **Pestaña Objeto:** tipo, textura, escala, rotación, flags (sólido, sonido, mensaje, warp, coleccionable, temporizador, desafío) y radio.
   **Mensajes** (5 idiomas), **Sonido** (reproduce los del DLC y los del juego), **Recursos** (texturas, modelo, modelos del juego) y
   **DLC** (título, número, personajes, bloqueo de región, icono).
5. **Número del DLC:** el archivo en la VMU es `SONICADV_nnn`. Los números menores que 200 son solo de Japón (el juego muestra solo
   texto japonés). Usa 200 o más (los originales usan 5xx).
6. **Menú Herramientas:** *Gestor de VMU* (listar, borrar, inyectar en un `.bin` de Flycast), *escribir partida de 130 emblemas*,
   *Modelos del juego*, *Ejecutar en Flycast*. Escribir en una VMU hace antes una copia de seguridad y se rechaza si Flycast está abierto.

Desafíos: un objeto **Desafío** inicia el cronómetro (ID = segundos / 10), los **Coleccionables** se numeran de 1 a N y un
**Temporizador** (ID = N) los cuenta.
