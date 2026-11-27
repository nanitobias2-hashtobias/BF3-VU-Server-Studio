# BF3 VU Server Studio v2.1

**Universal Portable Server & Offline/LAN Bot Launcher for Battlefield 3 (Venice Unleashed + fun-bots)**  
**Languages / Idiomas:** English (`EN`) | Español (`ES`) | Português (`PT`) | Deutsch (`DE`)

> **[Download Latest Release (v2.1.0)](https://github.com/nanitobias2-hashtobias/BF3-VU-Server-Studio/releases/latest)** | **[Read in English](#english)** | **[Leer en Español](#espa%C3%B1ol)**

### Screenshots / Capturas

| Match & Map (English) | Bots & AI Calibration |
| :---: | :---: |
| ![Match and Map EN](screenshots/01_match_and_map_en.png) | ![Bots and AI EN](screenshots/02_bots_and_ai_en.png) |

| Weapons & 1-Shot Bolt Snipers | Live RCON Server Control |
| :---: | :---: |
| ![Weapons and Damage EN](screenshots/03_weapons_damage_en.png) | ![Live RCON EN](screenshots/04_live_rcon_en.png) |

<details>
<summary><b>Vista en Español / Spanish UI Preview</b></summary>

![Partida y Mapa ES](screenshots/05_partida_mapa_es.png)

</details>

---

<a id="english"></a>
## English

**BF3 VU Server Studio** is a lightweight, standalone, zero-dependency Windows desktop studio that lets you configure, launch, and control a local **Battlefield 3 Venice Unleashed (VU)** bot server in seconds — without manually editing `Startup.txt`, `MapList.txt`, `ModList.txt`, or Lua config files.

It automatically detects your PC paths, calibrates `fun-bots` AI, installs the built-in `user-tweaks` mod (centered native static vehicle zoom + independent player weapon damage), prevents Zeus backend disconnects, and gives you a live Frostbite RCON dashboard.

### Key Features

- **4 Built-in Languages (`EN / ES / PT / DE`)**: Automatically detects your Windows language on first launch, switches the entire UI (including all 29 map names and 14 game modes) in real time, and syncs `fun-bots`'s in-game language (`en_EN`, `es_ES`, `pt_PT`, `de_DE`).
- **All 29 Maps (Base Game + All 5 DLCs)**: Organized by recommended player size (`64`, `32`, `16` players) with compatible game modes automatically filtered per map (`Conquest`, `Rush`, `TDM`, `Domination`, `Gun Master`, `Tank Superiority`, `Scavenger`, `Capture the Flag`, `Air Superiority`, `Squad DM`).
- **Smart AI & `fun-bots` Calibration**:
  - 4 difficulty presets (**Very Easy / Easy / Medium / Hard**) calibrating 20+ real `fun-bots` parameters (infantry/sniper/LMG/vehicle aim error, first-shot delay, reaction time, recoil control, FOV, max shoot distance).
  - Separate bot vehicle toggles (**Ground Vehicles**, **Helicopters**, **Jets**).
  - Bot class (`BotKit`), active weapon (`BotWeapon`), weapon sets (`WeaponSets`), and behavior toggles (revive, grenades, medkits/ammo).
  - Automatic `mod.db` cache cleanup so changes and the **F12** in-game menu (`IgnorePermissions = true`) always apply reliably.
- **Built-in `user-tweaks` Mod (Auto-Installed)**:
  - **Centered Native Static Vehicle Zoom (1.5x – 5.0x)**: Enables crisp, instant, crosshair-centered 1st-person zoom (`RMB` or `Z`) on ALL vehicles using native Frostbite `AlternateCameraViewData` (`worldSpaceLockEfficiency = 0.0`, zero shake, zero FOV desync).
  - **Independent Player vs. Bot Damage**: Customize your own damage multipliers across 10 weapon categories (Assault, Carbine, LMG, PDW, Bolt Sniper, Semi-Sniper, Shotgun, Pistol, Knife, Vehicles) completely separately from bot damage.
  - **1-Shot Bolt-Action Snipers**: Toggle 1-shot kills individually per bolt-action rifle (`SV98`, `M40A5`, `M98B`, `L96`, `JNG-90`) for the human player only.
- **Match Rules & Fast Respawn**:
  - 1-click presets (**Normal**, **Hardcore**, **Infantry Only**) + toggles for health regen, KillCam, minimap, friendly fire, vehicles, and `vars.unlockMode all`.
  - Custom ticket percentage (`50% – 1000%`), round time (`0 = Unlimited`), vehicle respawn (`10% – 300%`), and player respawn (`0% – 300%`).
- **Live RCON Control Panel**:
  - Switch maps, restart rounds, broadcast server chat, and execute any Frostbite RCON command live without restarting the server.
- **Zeus Disconnect Prevention & Anti-Lag**:
  - Polls RCON `serverInfo` until the server reaches `AcceptingPlayers` before launching VU Client — preventing *"You have been disconnected from the Zeus backend"* on 4-thread / modest CPUs.
  - 30Hz / Headless / 512-node low-ping mode + Normal process priority + automatic VU Server shutdown when VU Client closes.
  - 1-click copy for `connect 127.0.0.1:25200` (~1ms ping via in-game `~` console).
- **100% Universal & Portable**:
  - Zero external DLLs, zero installer required. Runs on Windows 7 / 8 / 10 / 11 (`.NET Framework 4.0+`, built into Windows).
  - Fits `1280x720`, `1366x768`, `1920x1080`, and higher cleanly.
  - Auto-detects `vu.exe` (via Windows Registry & common folders) and `Documents\Battlefield 3\Server`.
  - Portable `.ini` profiles + 3 ready-to-play templates (**Armored 64**, **Metro Chaos 32**, **Tactical Hardcore + 1-Shot Sniper**).

---

### Requirements (Prerequisites)

Before running **BF3 VU Server Studio**, you must have:

1. **A legal copy of Battlefield 3 on PC** (EA App / Origin or Steam) installed and launched at least once.
   - *DLC maps (`Back to Karkand`, `Close Quarters`, `Armored Kill`, `Aftermath`, `End Game`) require Battlefield 3 Premium / DLC files installed.*
2. **Venice Unleashed (VU)** client installed and linked to your VU account:
   - Official website: https://veniceunleashed.net/
3. **A free VU Server Key (`server.key`)**:
   - Generate a key at: https://veniceunleashed.net/keys
   - Place the downloaded `server.key` file inside your VU Server instance folder (by default: `Documents\Battlefield 3\Server\server.key`).
4. **The `fun-bots` mod** (for AI bots):
   - Official GitHub: https://github.com/Joe91/fun-bots/releases
   - Extract the `fun-bots` folder into: `Documents\Battlefield 3\Server\Admin\Mods\fun-bots\` (so `mod.json` is directly inside `Admin\Mods\fun-bots\mod.json`).
5. **Windows 7 / 8 / 10 / 11 (64-bit)** — `.NET Framework 4.0+` is already included in Windows (no extra downloads needed).

> **Note:** The `user-tweaks` mod (vehicle zoom + player weapon damage + 1-shot bolt snipers) is **embedded inside the launcher** and installed automatically — you do NOT need to download it separately!

---

### Installation & Quick Start

1. Download the latest release (`BF3-VU-Server-Studio-v2.1.zip`) and extract it to any folder (e.g., `Desktop` or `C:\Games\BF3-VU-Server-Studio\`).
2. Make sure `server.key` is in `Documents\Battlefield 3\Server\` and `fun-bots` is in `Documents\Battlefield 3\Server\Admin\Mods\fun-bots\`.
3. Double-click **`BF3-VU-Server-Studio.exe`**.
4. Open the **Paths & System** tab to verify that all 4 checks show `[OK]`:
   - `vu.exe` detected
   - `server.key` found
   - `fun-bots` detected
   - `user-tweaks` installed *(auto-installs on Save or Launch)*
5. Pick your **Map**, **Mode**, **Tickets**, **Bots**, and **Weapon / Zoom** settings (or load a 1-click template in **Profiles**).
6. Click **START SERVER + VU**:
   - The launcher saves all configs cleanly, boots the dedicated VU Server, waits until it connects to Zeus and finishes loading the map, then opens VU Client automatically.
7. Join your server from the VU Server Browser — or press **`~`** (tilde) in VU and paste `connect 127.0.0.1:25200` (copied in 1 click from the top bar) for **~1ms local ping**.

### In-Game Controls & Tips

- **`F12`**: Open the `fun-bots` live menu in-game (spawn/kick bots, change AI settings on the fly).
- **`Right Click` or `Z` (in vehicles)**: Toggle centered static vehicle zoom.
- **`~` (Tilde)**: Open VU console and type `connect 127.0.0.1:25200` for lowest latency.

### Troubleshooting

- **"You have been disconnected from the Zeus backend"**: Make sure **Open VU Client once server connects to Zeus** is enabled in *Paths & System* with at least `45s` timeout, and avoid running heavy background downloads during server boot.
- **F12 menu does not open in-game**: Ensure **In-game F12 menu for everyone (`IgnorePermissions`)** is checked in the *Bots & AI* tab, then click **Save Config** before starting the server.
- **High ping on local PC**: Enable **Anti-Lag / Low Ping (30Hz + Headless + 512 nodes)** in *Paths & System*, reduce bot count for 4-core CPUs (recommended 16–32 bots), and connect via `connect 127.0.0.1:25200`.
- **Windows SmartScreen warning**: Because this is a free, unsigned open-source tool, Windows may show *"Windows protected your PC"* on first run. Click **More info → Run anyway**, or compile the `.exe` yourself directly from `src/LauncherBF3.cs` using `build.bat`!

### Build From Source (100% Open Source)

No Visual Studio or NuGet packages required! Just double-click **`build.bat`** (uses Windows' built-in `.NET Framework 4.0 csc.exe` compiler to build `BF3-VU-Server-Studio.exe` from `src\LauncherBF3.cs`).

---

<a id="español"></a>
## Español

**BF3 VU Server Studio** es un launcher/estudio portable y liviano para Windows (sin instalador ni DLLs externas) que te permite configurar, iniciar y controlar tu propio servidor de **Battlefield 3 Venice Unleashed (VU) con bots** en segundos, sin editar archivos `.txt` ni `.lua` a mano.

Detecta automáticamente las rutas en cualquier PC, calibra la IA de `fun-bots`, instala automáticamente el mod incorporado `user-tweaks` (zoom estático centrado en todos los vehículos + daño independiente para tus armas), evita las desconexiones de Zeus e incluye un panel RCON en vivo.

### Funciones Principales

- **4 Idiomas Integrados (`EN / ES / PT / DE`)**: Detecta el idioma de tu Windows al abrir por primera vez, traduce toda la interfaz en tiempo real (incluidos los 29 mapas y 14 modos) y sincroniza automáticamente el idioma de `fun-bots` dentro del juego (`es_ES`, `en_EN`, `pt_PT`, `de_DE`).
- **Todos los 29 Mapas (Juego Base + los 5 DLCs)**: Ordenados por tamaño recomendado (`64`, `32`, `16` jugadores) con modos de juego compatibles filtrados automáticamente por mapa.
- **IA y Calibración Real de `fun-bots`**:
  - 4 presets de dificultad (**Muy Fácil / Fácil / Media / Difícil**) que ajustan más de 20 parámetros reales (precisión de infantería, snipers, LMGs y vehículos, demora del primer disparo, reacción, retroceso, FOV y distancia máxima).
  - Control separado de vehículos para bots (**Terrestres**, **Helicópteros**, **Aviones/Jets**).
  - Clases (`BotKit`), armas (`BotWeapon`), sets de armas y comportamiento (revivir, granadas, botiquines/munición).
  - Limpieza automática del caché en `mod.db` para que tus cambios y el menú **F12** (`IgnorePermissions = true`) siempre funcionen.
- **Mod `user-tweaks` Incorporado (Instalación Automática)**:
  - **Zoom Estático Centrado en TODOS los Vehículos (`1.5x – 5.0x`)**: Activable en 1 clic con **Click Derecho o tecla Z**, usando óptica nativa Frostbite en primera persona (perfectamente centrado en la mira, sin animación ni sacudidas).
  - **Daño de Tus Armas Independiente al de los Bots**: Ajustá el multiplicador de daño de tus 10 categorías de armas sin afectar a los bots.
  - **Francotiradores de Cerrojo de 1 Tiro**: Elegí exactamente qué rifles de cerrojo matan de un disparo (`SV98`, `M40A5`, `M98B`, `L96`, `JNG-90`) solo para el jugador humano.
- **Reglas Rápidas y Respawn Rápido**:
  - Presets de 1 clic (**Normal**, **Hardcore**, **Solo Infantería**) + checkboxes de regeneración de salud, KillCam, minimapa, fuego amigo, vehículos y desbloquear todas las armas (`vars.unlockMode all`).
  - Tickets (`50% – 1000%`), tiempo de ronda (`0 = Sin límite`), respawn de vehículos (`10% – 300%`) y respawn de jugador (`0% – 300%`).
- **Control en Vivo (RCON)**:
  - Cambiá de mapa, reiniciá la ronda, mandá mensajes al chat y ejecutá cualquier comando RCON sin reiniciar el servidor.
- **Anti-Lag, Estabilidad Zeus y Cierre Automático**:
  - Espera vía RCON a que el servidor termine de autenticar con Zeus y cargar el mapa antes de abrir VU Client, evitando el error *"You have been disconnected from the Zeus backend"*.
  - Modo Anti-Lag (`30Hz + Headless + 512 nodos`), prioridad Normal, cierre automático del servidor al salir de VU y botón de 1 clic para copiar `connect 127.0.0.1:25200` (~1ms de ping).
- **100% Universal y Portable**:
  - Compatible con Windows 7 / 8 / 10 / 11 y pantallas desde `1280x720` y `1366x768` en adelante.
  - Perfiles portables `.ini` + 3 plantillas listas para jugar (**Blindados 64**, **Infierno en Metro 32**, **Táctico Hardcore + Franco 1-Tiro**).

---

### Requisitos Previos (Obligatorios)

Para usar **BF3 VU Server Studio** necesitás:

1. **Battlefield 3 original en PC** (EA App / Origin o Steam), instalado y abierto al menos una vez.
   - *Para jugar mapas de DLC (`Back to Karkand`, `Close Quarters`, `Armored Kill`, `Aftermath`, `End Game`) necesitás tener Battlefield 3 Premium / DLCs instalados.*
2. **Venice Unleashed (VU)** instalado con tu cuenta vinculada:
   - Web oficial: https://veniceunleashed.net/
3. **Clave gratuita de servidor VU (`server.key`)**:
   - Generala gratis en: https://veniceunleashed.net/keys
   - Copiá el archivo `server.key` dentro de tu carpeta de servidor (por defecto: `Documentos\Battlefield 3\Server\server.key`).
4. **Mod `fun-bots`** (para jugar con bots):
   - Descarga oficial: https://github.com/Joe91/fun-bots/releases
   - Descomprimí la carpeta `fun-bots` dentro de `Documentos\Battlefield 3\Server\Admin\Mods\fun-bots\` (el archivo `mod.json` debe quedar directo dentro de esa carpeta).
5. **Windows 7 / 8 / 10 / 11 (64-bit)** — no requiere descargas extra (usa `.NET Framework 4.0+` que ya trae Windows).

> **Importante:** El mod `user-tweaks` (zoom de vehículos + daño de armas del jugador + francotiradores de 1 tiro) **ya viene incluido adentro del ejecutable** y se instala solo.

---

### Instalación y Uso Paso a Paso

1. Descargá `BF3-VU-Server-Studio-v2.1.zip` y descomprimilo en cualquier carpeta (por ejemplo el Escritorio o `C:\Juegos\BF3-VU-Server-Studio\`).
2. Verificá que `server.key` esté en `Documentos\Battlefield 3\Server\` y `fun-bots` en `Documentos\Battlefield 3\Server\Admin\Mods\fun-bots\`.
3. Ejecutá **`BF3-VU-Server-Studio.exe`**.
4. Entrá a **Rutas y Sistema** y chequeá que el diagnóstico muestre `[OK]` en `vu.exe`, `server.key` y `fun-bots` (`user-tweaks` se instala solo al guardar o iniciar).
5. Elegí tu **Mapa**, **Modo**, **Tickets**, **Bots** y **Armas/Zoom** (o cargá una plantilla en **Perfiles**).
6. Hacé clic en **INICIAR SERVIDOR + VU** y esperá a que se abra VU automáticamente.
7. Entrá desde el buscador de servidores de VU, o abrí la consola con la tecla **`~`** y pegá `connect 127.0.0.1:25200` (botón **Copiar IP**) para jugar con **~1ms de ping**.

### Compilar desde el Código Fuente

Código 100% abierto en un solo archivo (`src\LauncherBF3.cs`). No hace falta Visual Studio: hacé doble clic en **`build.bat`** y Windows lo compila directamente usando `.NET 4.0 csc.exe`.

---

## Credits & Disclaimer

- Built for the **Battlefield 3 / Venice Unleashed** community.
- Requires [Venice Unleashed](https://veniceunleashed.net/) and [fun-bots](https://github.com/Joe91/fun-bots).
- Not affiliated with EA, DICE, or Venice Unleashed. Licensed under the [MIT License](LICENSE).
