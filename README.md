# FL Cross Clipboard

Copia notas del Piano Roll en una ventana de FL Studio y pégalas en otra, con Ctrl+C y Ctrl+V.

*[English below](#english)*

## Para qué sirve

FL Studio no permite pegar notas de un proyecto abierto en otra ventana. Este programa lo hace posible. Se usa igual que siempre: **Ctrl+C** en un Piano Roll y **Ctrl+V** en el Piano Roll de la otra ventana.

## Instalación

1. Descarga el archivo `.zip` desde [Releases](../../releases/latest).
2. Descomprímelo.
3. Haz doble clic en `Instalar.bat`.

El programa queda funcionando en segundo plano (icono junto al reloj) y se inicia con Windows.

Si Windows muestra *"Windows protegió tu PC"*, pulsa **Más información → Ejecutar de todas formas**. Este aviso aparece con cualquier archivo `.bat` descargado de internet.

## Desinstalación

*Configuración → Aplicaciones → FL Cross Clipboard → Desinstalar*, o ejecuta `Desinstalar.bat`.

## Requisitos

- Windows 10 u 11 de 64 bits.
- FL Studio de 64 bits.
- No funciona en macOS.

## Transparencia

Este programa necesita permisos que conviene explicar:

- **Detecta las teclas Ctrl+C, Ctrl+X y Ctrl+V** mientras FL Studio está en primer plano. No registra ni guarda ninguna otra tecla.
- **Lee y modifica la memoria de FL Studio** para pasar las notas copiadas de una ventana a otra. Solo toca el portapapeles interno de FL y lo restaura justo después de pegar.
- **No se conecta a internet, no recopila datos** y no guarda nada en disco, salvo un registro de diagnóstico si tú lo activas.
- **El instalador no trae ningún ejecutable.** Compila el código fuente (`src/FLCrossClipboard.cs`) en tu propio equipo con el compilador que incluye Windows. Puedes leer todo el código antes de instalarlo.
- Algunos antivirus pueden avisar por estos permisos; es un falso positivo habitual en este tipo de herramientas.

Es un proyecto independiente y no tiene relación con Image-Line. Úsalo bajo tu responsabilidad y guarda tus proyectos con frecuencia.

## Problemas comunes

- **No pega:** haz clic en el Piano Roll de destino antes de pulsar Ctrl+V y comprueba que el icono de la bandeja indica *activo*.
- **FL Studio abierto como administrador:** en ese caso, el programa también debe ejecutarse como administrador.
- **Informar de un error:** crea un archivo vacío llamado `debug.on` en `%APPDATA%\FLCrossClipboard`, reinicia el programa y adjunta el `debug.log` que se genera al abrir un [issue](../../issues).

---

## English

Copy Piano Roll notes in one FL Studio window and paste them into another with Ctrl+C / Ctrl+V. FL Studio doesn't support this natively.

**Install:** download the `.zip` from [Releases](../../releases/latest), extract it and run `Instalar.bat`. **Uninstall:** *Settings → Apps*, or run `Desinstalar.bat`. **Requires** Windows 10/11 64-bit and 64-bit FL Studio.

**Transparency:** it only reacts to Ctrl+C/X/V while FL Studio is focused. It reads and briefly modifies FL's internal clipboard to transfer the notes, then restores it. It has no network access and collects no data. The installer ships no binaries: it compiles the source code on your machine using the compiler built into Windows. Not affiliated with Image-Line.

## Licencia / License

[MIT](LICENSE)
