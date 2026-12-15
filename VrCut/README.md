# VrCut

Editor gráfico para quitar partes (intro, escenas) de videos MP4 **sin perder calidad**.
Funciona en Mac y Windows, con archivos locales o directamente en un teléfono Android vía USB.

Los cortes se hacen copiando los datos del video (`ffmpeg -c copy`), sin volver a codificar:
la calidad es idéntica y el archivo resultante siempre es más pequeño que el original.

## Requisitos

| | Mac (Homebrew) | Windows (winget) |
|---|---|---|
| .NET 10 SDK | `brew install dotnet` | `winget install Microsoft.DotNet.SDK.10` |
| ffmpeg | `brew install ffmpeg` | `winget install Gyan.FFmpeg` |
| adb (solo para el teléfono) | `brew install android-platform-tools` | `winget install Google.PlatformTools` |

En el teléfono: activa **Opciones de desarrollador → Depuración USB** y acepta el aviso al conectarlo.

## Ejecutar

```bash
cd VrCut
dotnet run -c Release
```

Para generar un ejecutable independiente:

```bash
dotnet publish -c Release -r osx-arm64 --self-contained   # Mac con Apple Silicon
dotnet publish -c Release -r win-x64 --self-contained     # Windows
```

## Uso

1. Arriba elige **Esta computadora** o **Teléfono Android** y la carpeta (doble clic para entrar en subcarpetas).
2. Ordena la lista por **nombre, fecha o tamaño** (el botón de al lado invierte el orden).
3. Selecciona un video y pulsa **📥 Importar** (o Enter / doble clic): aparecen las miniaturas en el
   timeline y la vista previa del cuadro. Un clic simple solo selecciona, no carga nada.
4. Haz clic o arrastra en el timeline para mover el cabezal (flechas: ±1 s, Shift+flechas: ±10 s).
5. Pulsa **Marcar inicio (I)** y **Marcar fin (O)** para cada parte a borrar (se ve en rojo).
   **✂ Inicio → aquí** quita la intro de un solo clic.
6. **Exportar sin pérdida**: guarda `cut_<nombre>.mp4` junto al original (o lo reemplaza).
   Si el video viene del teléfono, el resultado se envía de vuelta a la misma carpeta.

### Cortes marcados en el visor (VrView)

En el **modo edición** de VrView se marcan en el visor las partes a quitar; se guardan en el
`vrview.json` de la carpeta elegida en el teléfono. Al **importar** el video en VrCut (local o desde
el teléfono), VrCut busca ese archivo en la carpeta del video y en las de arriba y:

- carga los **cortes del visor** en el timeline (en rojo, ajustados a keyframe si está activado) para
  revisarlos, cambiarlos o añadir más;
- muestra las **marcas del visor** como banderitas amarillas;
- con **Actualizar vrview.json del visor** (activado por defecto) al exportar **mueve las marcas y la
  posición** para que sigan en la misma escena: con 0:00–3:00 cortado, una marca en 8:00 queda en
  5:00. Una marca que caía dentro de un corte pasa al punto del corte. Se usan los cortes reales
  (después de ajustarlos a keyframe), así que las marcas coinciden con el video exportado.

Con **Guardar copia**, `cut_nombre.mp4` recibe las marcas movidas y el formato, y el original se queda
como estaba pero sin cortes pendientes. Con **Reemplazar el original**, se actualiza su propia entrada.
Si los cortes se marcaron sobre otra versión del archivo (su duración no coincide), no se cargan.

VrCut vuelve a leer `vrview.json` justo antes de escribirlo. VrView, a su vez, nota el cambio al
volver a la app y recarga en lugar de sobrescribir; aun así, lo más seguro es tener VrView cerrado o
en la lista mientras exportas.

**En la lista de archivos**, VrCut lee el `vrview.json` de la carpeta abierta (o el de una carpeta de
arriba):

- cada video muestra sus **🔖 marcas** y sus **✂ partes marcadas para quitar** en el visor, con el tiempo
  que se quitará (`✂ 2 (−7:15)`); **Ordenar: Minutos a borrar** pone primero los que más pierden;
- si el archivo está en una carpeta con subcarpetas (por ejemplo `MyVids/vrview.json` con los videos en
  `MyVids/3d`), también aparecen los videos de las subcarpetas que el archivo conoce, con su ruta
  (`3d/video.mp4`). Así la carpeta elegida en el visor se ve completa, aunque en su raíz no haya videos;
- **🔖 Solo con marcas** deja solo los videos con marcas o cortes, los que quedan por cortar.

### Cortar todo desde la terminal

Para cortar de una vez todos los videos con partes marcadas en el visor (los de la carpeta y sus
subcarpetas, según su `vrview.json`), sin abrir la ventana:

```bash
cd VrCut
dotnet run -c Release -- cortar /sdcard/MyVids --prueba   # solo lista lo que cortaría
dotnet run -c Release -- cortar /sdcard/MyVids            # corta y reemplaza los originales
```

Una ruta que no existe en la computadora se busca en el teléfono por adb. Cada video se corta como en la
ventana (cortes ajustados a keyframe, marcas y posición movidas en `vrview.json`) y reemplaza al
original; con `--copia` se guarda `cut_nombre.mp4` al lado. Va del más chico al más grande y, si el
teléfono no tiene espacio para el original y el cortado a la vez, borra el original antes de enviar el
nuevo (la copia en la computadora lo devuelve si el envío falla). Un video con error no detiene a los
demás; al final da un resumen. Ctrl+C se detiene después del paso en curso sin dejar videos a medias.

Antes de reemplazar un original (aquí y en la ventana) se comprueba que la copia del teléfono llegó entera,
que cada parte y el video unido duran lo que deben, y que lo enviado pesa lo mismo. Si algo no cuadra, ese
video se marca con ❌ y el original y sus marcas quedan como estaban.

### Archivos temporales

VrCut guarda en la carpeta temporal del sistema (`vrcut-<número>`) la copia del video que trae del
teléfono (solo una a la vez), las partes de una exportación y el video cortado antes de subirlo. Al
cerrar la ventana la borra; al abrir VrCut borra también las que dejaron cierres forzados.
**🧹 Temporales** (arriba a la derecha) dice cuánto ocupan y los borra en ese momento; si el video
abierto viene del teléfono, se cierra.

### Renombrar y borrar

- **✏️ Renombrar** (F2 o clic derecho): el nombre aparece seleccionado sin la extensión.
- **🗑 Borrar** (Supr o clic derecho): puedes seleccionar varios videos con Cmd/Ctrl+clic o Shift+clic.
  En Mac van a la Papelera (la primera vez macOS pide permiso para controlar Finder) y en Windows a la
  Papelera de reciclaje. **En el teléfono se borran definitivamente**: Android no tiene papelera por USB.
- Las carpetas se pueden renombrar pero no borrar, para evitar accidentes.

### Keyframes

Sin volver a codificar, cada parte conservada debe empezar en un *keyframe* (las marcas azules
bajo el timeline). Con **Ajustar a keyframe** activado, el final de cada corte se mueve al siguiente
keyframe, así nunca queda un pedazo de la escena borrada. El resultado coincide con lo que ves.

### Videos VR

- **Vista de un ojo (SBS)** muestra solo la mitad izquierda en las miniaturas de videos lado a lado.
- Se usa el prefijo `cut_` para que las etiquetas al final del nombre (`_180_LR`, `_360_TB`...) sigan funcionando.
- Se intenta conservar la metadata esférica (`-strict unofficial`); si tu visor no detecta el formato,
  basta con la etiqueta en el nombre.
