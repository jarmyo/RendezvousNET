# Análisis de producto: VrView (con VrBrowser y VrCut)

Fecha: 2026-12-08 · Alcance: lectura del código en `src/VrView`, `src/VrView.Core`, `src/VrBrowser`,
`tests/` y los README; VrCut solo para el flujo completo. No se ejecutó la app.

Convenciones: **Impacto** alto / medio / bajo · **Esfuerzo** S (horas, un archivo o dos), M (1–3 días,
varias piezas y tests), L (más de 3 días o un cambio de modelo de datos). Las rutas son relativas a
`src/` salvo que se diga otra cosa.

---

## 0. Resumen

VrView ya hace mucho y lo hace con cuidado: formatos, perfiles, anti-deriva, marcas, cortes con
VrCut, ventanas idénticas en el visor y en la pantalla táctil (`VrView.Core/Windows.cs:5-9`). Los
problemas que más pesan no son de funciones que falten, sino de **acceso y riesgo**:

1. Lo más frecuente dentro del visor (recentrar, saltar entre marcas, aleatorio) está a 2–3 ventanas,
   mientras que acciones raras o peligrosas (Salir, Mover, Borrar, borrar datos) están a una mirada.
2. La **mirada sostenida** (1,4 s) dispara igual un «Pausa» que un «Borrar permanentemente» o un
   «Salir». No hay una segunda barrera para lo destructivo.
3. **No hay memoria de lo visto**: solo se recuerda *un* último video, y al terminar un video su
   posición vuelve a 0, así que vuelve a contar como «Sin ver» / «nuevo».
4. La **lista del teléfono** y la **Biblioteca del visor** son dos productos distintos: la del visor
   tiene miniaturas, filtros, orden y carpetas recientes; la del teléfono no.
5. El texto de las ventanas en el visor queda en ~0,8–1,15° de altura con el tamaño por defecto, al
   límite de lo legible en un Cardboard, y varios objetivos de mirada miden ~2°.

---

## 1. Consistencia

### 1.1 Barra del reproductor en el visor vs. controles táctiles

| | Visor (`VrView.Core/Windows.cs:64-73`) | Táctil (`VrView/PlayerActivity.cs:649-737`) |
|---|---|---|
| Salir | «Salir» (última de la fila 2) | «← Lista» (primera arriba) |
| Recentrar | **no está** | «Recentrar» abajo |
| ◀ Marca / Marca ▶ | **no están** (solo en la ventana Marcas o L2/R2) | sí, junto a «＋ Marca» |
| ✂ Editar | penúltima de la fila 2 | tercera arriba |
| Vista VR/pantalla | solo en Ajustes → Visor | botón «Vista: …» arriba |
| Nombrar marca | **imposible** | «✎ Nombrar marca» |
| Anterior / Siguiente | «\|◀ Anterior», «Siguiente ▶\|» | «\|◀», «▶\|» |
| ±10 s | «◀◀ 10 s» | «◀◀ 10» |

- **Hoy**: la clase `Windows` promete «both always offer the same functions» (`Windows.cs:6-7`), pero
  la barra táctil es otra construcción, con otro orden y otras funciones.
- **Propuesta**: un único orden canónico para ambas: `[Anterior] [−10] [▶/II] [+10] [Siguiente] ·
  [◀ Marca] [＋ Marca] [Marca ▶] · [Recentrar] [Vol −] [Vol +]` y, en la segunda fila, ventanas en el
  mismo orden que arriba en táctil. Mismos textos (con unidades «10 s» en ambos). «Salir» y «← Lista»
  deben ser el mismo texto («← Lista» es más claro: dice adónde vas).
- **Impacto** medio · **Esfuerzo** S.

### 1.2 «Salir» al lado de «✂ Editar»

- **Hoy**: `Btn(MenuAction.Exit, T("Exit"))` es el último botón de la fila de ventanas
  (`Windows.cs:73`, también `:109` en modo edición) y hace `Finish()` sin preguntar
  (`VrView/PlayerActivity.Windows.cs:125`). Te saca del visor a una lista 2D que no se puede usar con
  el teléfono puesto.
- **Propuesta**: quitarlo de la barra (Atrás/B ya sale, `PlayerActivity.cs:922-928`), o dejarlo pero
  pedir confirmación en el visor («¿Volver a la lista del teléfono?»), como ya se hace con Borrar.
- **Impacto** alto (salida accidental frecuente con mirada) · **Esfuerzo** S.

### 1.3 Estilos de interruptor mezclados

- **Hoy** hay cuatro formas de decir «sí/no»:
  - `Toggle` real: «Aleatorio» en Biblioteca (`Windows.cs:563`), «Subcarpetas» (`:562`).
  - `Tile` con texto «X: sí/no»: «Saltar cortes: sí» (`:119`), «Borrar: sí» (`:162`, `:309`).
  - Botón que cicla: «Repetir: todo» (`:564`), «Ordenar: nombre» (`:567`).
  - En el teléfono, botones «Aleatorio: sí» (`MainActivity.cs:177`) y una casilla
    «Incluir subcarpetas» (`:123`).
- **Propuesta**: `Toggle` para todo lo binario (aleatorio, subcarpetas, saltar cortes); `Tile` en grupo
  para lo de 3 opciones (Repetir: no/todo/uno, Orden: nombre/avance/tamaño/fecha) en lugar de botones
  que ciclan a ciegas, porque con la mirada cada ciclo cuesta 1,4 s y no ves las opciones.
- **Impacto** medio · **Esfuerzo** S.

### 1.4 Cerrar / volver: cinco palabras para lo mismo

- **Hoy**: «✕» (todas), «Volver» (Marcas, Cortes, Info, Horizonte, Audio), «Cancelar» (Mover, Borrar),
  «✓ Listo» (Formato), «Listo» (opciones de VrBrowser con selección múltiple), «✓ Terminar»
  (calibración), «✕ Salir de pantalla completa» (VrBrowser, `Windows.Browser.cs:186`, que usa el mismo
  glifo ✕ que cerrar ventana).
- Además, en el visor tocar fuera de cualquier botón **cierra todas las ventanas**
  (`VrView/Gl/VrRenderer.cs:220` → `MenuAction.Hide` → `CloseWindow(all: true)`), mientras que B/Atrás
  cierra solo una (`PlayerActivity.cs:922-928`). En VrBrowser el mismo toque fuera solo vuelve a la
  barra (`VrBrowser/VrBrowserActivity.cs:792-796`).
- **Propuesta**: «✕» = cerrar todo; «← Volver» = una ventana atrás (siempre abajo a la izquierda, mismo
  sitio en todas); «Cancelar» solo en confirmaciones. El toque en vacío debería comportarse como Atrás
  (una ventana), igual que en VrBrowser: un toque que se escapa un poco del botón no debería tirar
  toda la navegación.
- **Impacto** medio · **Esfuerzo** S.

### 1.5 Iconos y emoji

- **Hoy**: llevan icono «⚙ Ajustes», «✂ Editar», «📁 Mover», «🗑 Borrar video»; no lo llevan
  Formato, Horizonte, Info, Biblioteca, Marcas, Audio. En VrBrowser casi todo lleva icono
  («🔍 Dirección», «⌨ Teclado», «★ Favoritos», «🎬 Reproductor», «📱 Pantalla del teléfono»,
  `Windows.Browser.cs:84-100`).
- **Propuesta**: o icono en todos los botones que abren ventana (🎞 Formato, 🌅 Horizonte, ℹ Info,
  📚 Biblioteca, 🔖 Marcas, 🔊 Audio y subt.) o en ninguno. Con mirada y texto pequeño, un icono
  ayuda a reconocer sin leer; recomiendo «en todos», y el mismo set en las dos apps. VrCut ya usa
  🔖 para marcas: usar el mismo.
- **Impacto** bajo-medio · **Esfuerzo** S.

### 1.6 Terminología entre apps

| Concepto | VrView | VrBrowser teléfono | VrBrowser visor |
|---|---|---|---|
| Videos detectados en la página | — | «🎬 Videos (n)» (`BrowserActivity.cs:229`) | «🎬 Reproductor (n)» (`Windows.Browser.cs:98`) |
| Cerrar la app | «Salir» / «← Lista» | «✕ Cerrar» (`BrowserActivity.cs:171`) | «Salir» |
| Momentos guardados | «Marcas» (en inglés «Bookmarks») | — | — |
| Sitios guardados | — | «★ Favoritos» | «★ Favoritos» |

- En inglés, «Bookmarks» para momentos del video choca con el sentido de «bookmarks» de navegador,
  justo en el par de apps que conviven. VrCut habla de «marcas» con 🔖.
- **Propuesta**: en inglés «Markers» (o «Moments»); en VrBrowser un solo nombre para el botón de
  videos detectados en las dos pantallas (p. ej. «🎬 Videos (n)», y que dentro del visor el destino
  quede claro con «▶ en VrView»).
- **Impacto** bajo · **Esfuerzo** S (hay que tocar `Translations.cs` y los tests de textos).

### 1.7 Textos y traducciones puntuales

- Alemán: «|◀ Previous» → «|◀ Zurück» (`VrView.Core/Translations.cs:10`) y «Back» → «Zurück» (`:98`):
  la misma palabra para «video anterior» y «volver». Igual en el asistente («◀ Zurück», `:245`).
  Propuesta: «|◀ Vorheriges».
- «Vol −» / «Vol +» están sin traducir (`Windows.cs:68`, `PlayerActivity.cs:736-737`); aceptable, pero
  en es/fr podría ser «🔉 / 🔊».
- README mezcla «vídeo» y «video»; la interfaz usa siempre «video». Unificar el README.
- README afirma que el horizonte se guarda «por video o por perfil» y que «mirar abajo» «se puede
  desactivar»; en el código el horizonte es solo por video (`FolderSettings.cs:64-65`, ventana
  Horizonte «this video only», `Windows.cs:607`) y el interruptor de mirar abajo no está en Ajustes
  (ver 2.6).
- Comentario XML de `DeleteModel` quedó encima de `MoveModel` (`VrView.Core/UiModel.cs:157-166`).
- **Impacto** bajo · **Esfuerzo** S.

### 1.8 Mensajes: dentro del visor en VrView, en Toast en VrBrowser

- **Hoy**: VrView muestra los avisos dentro del visor cuando está en modo VR (`PlayerActivity.cs:347-357`,
  `Notify`). VrBrowser usa `Toast` incluso en su actividad VR (`VrBrowser/VrBrowserActivity.cs:740,
  763, 843`): «Sitio guardado», «Nada donde escribir», «No hay video en esta página» no se ven con el
  visor puesto.
- **Propuesta**: reutilizar `_renderer.Notice` (ya existe en el motor compartido) en VrBrowser.
- **Impacto** medio · **Esfuerzo** S.

### 1.9 Error de reproducción abre la barra táctil también en modo VR

- **Hoy**: si ningún video de la lista se puede reproducir, `OnPlaybackError` llama a
  `ShowOverlay(true)` sin mirar si estás en el visor (`PlayerActivity.cs:530`). `OnCompletion` sí lo
  distingue (`:497-499`).
- **Propuesta**: en VR abrir la ventana del reproductor (o una ventana de error con «Biblioteca» y
  «Reintentar»).
- **Impacto** medio · **Esfuerzo** S.

---

## 2. Funciones y su lugar

### 2.1 Coste en pasos de lo frecuente (dentro del visor, sin mando)

| Tarea | Hoy | Pasos (toques / miradas) | Propuesta | Pasos |
|---|---|---|---|---|
| Recentrar | Barra → Horizonte → «Recentrar con la cabeza» → mirar y quedarse quieto 2 s; o Ajustes → Seguimiento → igual | 3 + espera | Botón «⟲ Recentrar» en la barra (instantáneo, como Y/R) **y** pulsación larga del botón del visor | 1–2 |
| Reanudar el último | Barra → Biblioteca → «▶ Continuar» (`Windows.cs:550`) | 3 | Al abrir la app, entra directo al último video en su posición (opción) o primer elemento de una fila «Seguir viendo» | 0–2 |
| Saltar a la siguiente marca | Barra → Marcas (n) → «Marca ▶» o mirar miniatura | 3 | «◀ Marca / Marca ▶» en la barra (como en táctil) | 2 |
| Añadir marca | Barra → «＋ Marca» | 2 | igual (bien) | 2 |
| Cambiar formato a 180 SBS | Barra → Formato → 180° → Lado a lado → ✓ Listo | 5 | Fila de «formatos rápidos» en la barra o en la cabecera de Formato (180 3D, 360, Plano 3D, Plano) | 2–3 |
| Aleatorio / repetir | Barra → Biblioteca → interruptor | 3 | En la barra (o en el subtítulo, tocable) | 2 |
| Mover a otra carpeta | Barra → Info → 📁 Mover → carpeta | 4 | Barra → «Video…» → Mover → carpeta, o desde la Biblioteca | 3–4 |
| Borrar | Barra → Info → 🗑 → «A la papelera» | 4 | igual de largo está bien, pero en una ventana «Video» y no en «Info» | 4 |
| Siguiente video | Botones laterales ◀ ▶ (mirada) | 1 | bien | 1 |

### 2.2 «Info» esconde las acciones sobre el archivo

- **Hoy**: la ventana Información (`Windows.cs:321-338`) mezcla datos técnicos con «Editar formato»
  (duplica el botón Formato), «📁 Mover» y «🗑 Borrar video». Nadie busca «borrar» dentro de «Info».
- **Propuesta**: renombrar a «📄 Video» (o «Archivo») con dos zonas: acciones arriba (Mover, Borrar,
  Renombrar marcas, Borrar datos del video — que hoy está en Ajustes → Datos, `Windows.cs:459`) y
  datos técnicos abajo plegados. Quitar «Editar formato» de ahí o dejarlo como enlace secundario.
- **Impacto** medio · **Esfuerzo** S-M.

### 2.3 Ajustes → Datos mezcla configuración global con datos del video actual

- **Hoy**: en Ajustes (global) aparecen «Datos de este video» y «Formato de la carpeta» como botones
  rojos que borran al instante, sin confirmación (`Windows.cs:459-460`,
  `PlayerActivity.Windows.cs:228-232`), y la lista de perfiles con «Borrar» directo (`:227`).
- **Propuesta**: llevar lo «de este video / esta carpeta» a la ventana Video (2.2) y a Formato
  («Volver a automático» ya existe), y pedir confirmación en el visor para borrar perfiles y datos.
- **Impacto** medio · **Esfuerzo** S.

### 2.4 Barra del reproductor sobrecargada en la fila de ventanas

- **Hoy**: 9 botones en la fila 2 (`Windows.cs:69-73`), con Formato, Horizonte, Audio, Info,
  Biblioteca, Ajustes, Editar y Salir al mismo nivel. Horizonte y Audio se usan rara vez por video;
  Recentrar (muy frecuente en Cardboard) no está.
- **Propuesta**: fila 2 = `[🔖 Marcas (n)] [🎞 Formato] [📚 Biblioteca] [⟲ Recentrar] [✂ Editar] [⋯ Más]`;
  «⋯ Más» abre una ventana con Horizonte, Audio y subtítulos, Video (info/mover/borrar), Ajustes,
  Vista VR/pantalla y Volver a la lista. Menos botones → objetivos más anchos (ver 4.1).
- **Impacto** alto · **Esfuerzo** S-M (layout + `WindowsTests`).

### 2.5 Nombrar marcas solo en táctil

- **Hoy**: «✎ Nombrar marca» solo existe en la barra táctil (`PlayerActivity.cs:667-669`,
  `PlayerActivity.Windows.cs:644`), y abre un diálogo Android.
- **Propuesta**: VrBrowser ya tiene un teclado en VR completo (`Windows.Browser.cs:105-151`). Llevarlo a
  `VrView.Core` como ventana genérica de texto y usarlo para nombrar marcas y renombrar perfiles en el
  visor. Ofrecer además nombres rápidos (p. ej. «Inicio», «Mejor parte», «Volver aquí») como tiles.
- **Impacto** medio · **Esfuerzo** M.

### 2.6 Ajustes que existen pero no se pueden cambiar / listas cortadas

- «Mirar abajo abre el menú»: hay acción, ajuste y lógica (`VrMenu.cs:22`, `AppSettings.cs:172`,
  `PlayerActivity.Windows.cs:209`, `VrRenderer.cs:525`) pero **no hay fila en Ajustes → Controles**
  (`Windows.cs:420-429`). Quien ve acostado o mirando al suelo no puede apagarlo.
- Biblioteca muestra como mucho **6 carpetas** (`Windows.cs:555`) aunque se guardan 8 recientes
  (`AppSettings.cs:239`): la 7.ª y 8.ª no se pueden elegir en el visor.
- Ajustes → Datos muestra **4 perfiles** (`Windows.cs:456`), sin páginas.
- Audio y subtítulos muestra **5 pistas** de cada tipo (`Windows.cs:621, 624`).
- **Propuesta**: añadir el interruptor; paginar carpetas/perfiles/pistas como ya se hace en Mover y en
  las opciones de VrBrowser.
- **Impacto** medio · **Esfuerzo** S.

### 2.7 Modo «Borrar: sí» en Marcas y Cortes

- **Hoy**: se activa un modo y luego **mirar** una miniatura la borra (`Windows.cs:309`, `:162`;
  `PlayerActivity.Windows.cs:624-641`). Mirar miniaturas es justo lo que uno hace para elegir; con el
  modo olvidado activado, se borran por mirarlas. No hay deshacer.
- **Propuesta**: quitar el modo; al elegir una marca abrir una mini-ventana «Ir · Renombrar · Borrar»
  (o un ✕ pequeño en la esquina de cada miniatura que no se active por mirada, solo con toque). Añadir
  «Deshacer» en el aviso tras borrar.
- **Impacto** medio-alto · **Esfuerzo** S-M.

### 2.8 «Formato rápido»

- **Hoy**: el editor de formato es muy completo (`Windows.cs:179-275`), pero para el caso común
  (archivo sin etiquetas que se ve mal) hay que entrar al editor grande y elegir proyección + ojos.
  VrBrowser ya tiene una rejilla de formatos manuales (`Windows.Browser.cs:192-209`,
  `VideoFormat.ManualChoices`).
- **Propuesta**: reutilizar esa rejilla como «Formato rápido» desde la barra, con «Ajuste fino…» para
  el editor completo. Mismo patrón en las dos apps.
- **Impacto** medio · **Esfuerzo** S.

### 2.9 La lista del teléfono vs. la Biblioteca del visor

| | Lista del teléfono (`MainActivity.cs`) | Biblioteca del visor (`Windows.cs:544-590`) |
|---|---|---|
| Miniaturas | no | sí (con caché) |
| Duración | no | sí |
| Formato | «formato automático» si no hay override (`MainActivity.cs:496`) | etiqueta corta del formato detectado |
| Filtros / orden | no (siempre orden natural) | 6 filtros, 3 órdenes |
| Carpetas recientes | no (solo «Elegir carpeta») | sí |
| Mover | no (solo Reproducir / Borrar al mantener, `:287`) | sí (desde Info) |
| Ajustes del visor | solo QR | todo |

- **Propuesta**: la app ya sabe pintar cualquier ventana en táctil (`VrView/WindowView.cs`). La pantalla
  principal podría ser la misma Biblioteca en `WindowView` (o una versión nativa que use el mismo
  `LibraryModel`), más «Elegir carpeta», «Visor (QR)» y «Ajustes». Así hay un solo modelo mental.
- **Impacto** alto · **Esfuerzo** M-L.

### 2.10 «▶ Reproducir» en el teléfono ignora dónde ibas

- **Hoy**: «▶ Reproducir» empieza por el primero o uno al azar (`MainActivity.cs:426-431`); «Continuar»
  es otro botón más abajo, debajo de la casilla de subcarpetas y oculto si no hay último video
  (`:132-134`, `:181-191`).
- **Propuesta**: el botón principal debe ser «▶ Continuar: <nombre> (12:34)» cuando hay algo a medias,
  con «Reproducir desde el principio» como secundario.
- **Impacto** medio · **Esfuerzo** S.

### 2.11 Flujo de cortes con VrCut

- Biblioteca muestra «✂ n» por video (`PlayerActivity.Windows.cs:921`) pero no hay filtro «Con cortes»
  (sí «Con marcas», `UiModel.cs:124`). VrCut sí lo tiene («🔖 Solo con marcas», que incluye cortes).
- No hay en VrView un resumen «En esta carpeta: 7 videos con cortes pendientes, −42 min» que te diga
  cuándo toca ir a la computadora.
- **Propuesta**: filtro «✂ Con cortes» y una línea de resumen en la Biblioteca/lista; el mismo vocabulario
  e icono que en VrCut.
- **Impacto** medio (para quien edita) · **Esfuerzo** S.

### 2.12 Avisos repetidos

- «Para guardar vrview.json en la carpeta, elígela otra vez en la lista» se muestra al abrir **cada**
  video de una carpeta de solo lectura (`PlayerActivity.cs:389-390`).
- **Propuesta**: una vez por sesión y carpeta, y un indicador fijo (🔒) en el subtítulo.
- **Impacto** bajo · **Esfuerzo** S.

---

## 3. Lo que falta para ser más útil

| # | Función | Por qué (lo que se ve en el código) | Impacto | Esfuerzo |
|---|---|---|---|---|
| 3.1 | **Historial / «Seguir viendo»** con los últimos N videos de todas las carpetas | Solo existen `LastVideoUri` / `LastVideoName` (`AppSettings.cs:24-30`) y el «▶ Continuar» de la Biblioteca usa ese único valor (`PlayerActivity.Windows.cs:941-952`). Cambiar de video pierde el «continuar» del anterior. | alto | M |
| 3.2 | **Marcar como visto** y fecha de última reproducción | Al terminar, la posición se pone a 0 (`PlayerActivity.cs:491`) y `VideoState` no guarda ni «visto» ni fecha (`VrView.Core/VideoState.cs:9-36`). Resultado: el filtro «Sin ver» (`PlayerActivity.Windows.cs:885`) y la etiqueta «nuevo» (`:920`) incluyen lo ya visto completo. Añadir `watched` / `lastPlayed` al JSON v2 (`FolderSettings.cs`) y que VrCut los respete. | alto | M |
| 3.3 | **Orden por fecha / recientes** | `FolderScanner` no pide `COLUMN_LAST_MODIFIED` (`VrView/FolderScanner.cs:11-17`) y los órdenes son nombre/avance/tamaño (`UiModel.cs:125`). VrCut ya ordena por fecha: el visor debería poder mostrar «lo último que copié» primero. | medio-alto | S |
| 3.4 | **Recentrado al alcance** | Solo con Y/R en mando (`PlayerActivity.cs:977-979`), o en Horizonte/Ajustes con captura de 2 s. El recentrado automático al empezar cada video existe y es solo de lado (`PlayerActivity.cs:391`). Propuesta: botón en la barra, pulsación larga del botón del visor (>0,8 s; hoy `OnTap` solo distingue toques <400 ms, `:862`) y, opcional, recentrar al abrir el menú si llevas mucho girado. | alto | S |
| 3.5 | **Velocidad de reproducción** (0,5×–2×) | No se usa `PlaybackParams` en ningún sitio. Útil para revisar videos largos y para el modo edición. | medio | S |
| 3.6 | **Saltos configurables / doble toque** | Saltos fijos de 10 s (y 60 s con L2/R2 sin marcas, `PlayerActivity.cs:1009-1018`). En el visor sin mando no hay saltos de 30–60 s. Propuesta: ±30 s en la barra o mantener la mirada en «10 s ▶▶» ya acelera (es `repeat: true` pero sin aceleración, `Windows.cs:65-66`): marcarlo `Accelerate`. | medio | S |
| 3.7 | **Primera vez / onboarding** | No hay flujo inicial. El asistente de calibración (lentes, menú, distorsión) y el QR del visor están escondidos en Ajustes → Visor y en un botón de la lista. Propuesta: la primera vez que se entra al visor, ofrecer el asistente de 3 pasos y explicar «toca = abrir/elegir, mira 1,4 s = pulsar». | medio-alto | M |
| 3.8 | **Búsqueda** (teléfono) | No hay búsqueda por nombre en la lista del teléfono; con carpetas grandes y paginación de 8 en el visor (`UiModel.cs:123`) cuesta llegar. En el visor, en lugar de teclado, un índice por letra o «ir a página» basta. | medio | S (teléfono) / M (visor) |
| 3.9 | **Favoritos de video** (no de momentos) | Solo hay marcas por momento; filtrar «Con marcas» se usa de facto como favoritos. Un ★ por video (y filtro) es más directo. | medio | S-M |
| 3.10 | **Deshacer** tras borrar marca/corte/perfil y tras mover | Ninguna de esas acciones tiene vuelta atrás (`PlayerActivity.Windows.cs:579-597`, `:624-641`). Mover tiene `MoveDocument` reversible. | medio | S |
| 3.11 | **Temporizador de apagado / bloqueo** | `KeepScreenOn` siempre (`PlayerActivity.cs:101`); con repetir «todo» la reproducción no acaba nunca. Un «parar al terminar este video / en 30 min» evita batería y calor. | bajo-medio | S |
| 3.12 | **Fotos VR (180/360 JPG)** | `MediaUtil.IsVideo` solo acepta video (`VrView.Core/MediaUtil.cs:8-18`). Muchas cámaras VR180/360 generan fotos con los mismos formatos; el motor ya proyecta texturas. | bajo-medio | M-L |
| 3.13 | **Ajuste de imagen** (brillo/contraste) y **volumen > sistema** | No existe; en Cardboard el brillo del teléfono suele bajar. | bajo | M |
| 3.14 | **Acceso a VrBrowser y a «Videos web» desde VrView** | VrView no enlaza VrBrowser ni muestra los videos web guardados; viven solo en VrBrowser (`VrBrowser/WebVideosDialog.cs`). Una carpeta virtual «★ Videos web» en la Biblioteca cerraría el círculo. | bajo-medio | M |

---

## 4. Interfaz gráfica

### 4.1 Tamaños en el visor (cálculo a partir del layout)

Las ventanas se dibujan a 2 m (`VrRenderer.cs:38`) y se escalan por «Tamaño» (pequeño 0,6 /
**mediano 0,8 por defecto** / grande 1,0, `UiModel.cs:30`, `ControlsSize = 1` en `:12`). Con el valor
por defecto:

| Elemento | Tamaño | Ángulo aprox. | Fuente |
|---|---|---|---|
| ✕ cerrar | 8,8 × 8,8 cm | **2,5°** | `UiModel.cs:130-134` |
| Botón de la barra (fila 1, 8 botones) | 19 × 13 cm | 5,4° × 3,8° | `Windows.cs:64-68` |
| Filtros de Biblioteca (6) | 16 × 7,3 cm | 4,6° × **2,1°** | `Windows.cs:566` |
| Carpeta en Biblioteca | 46 × 6,8 cm | ancho × **1,9°** | `Windows.cs:557` |
| «◀ Página / Página ▶» Biblioteca | 37 × 7,3 cm | × **2,1°** | `Windows.cs:583-585` |
| Fila de Ajustes | 8,6 cm alto | 2,5° | `Windows.cs:489` |
| − / + de deslizadores en Formato | 7,4 × 7 cm | **~2°** | `Windows.cs:688-693` |
| Título de ventana (texto) | 4 cm | 1,15° | `MenuPainter.cs:60` |
| Subtítulo / texto de botón | 2,9–3,2 cm | **0,8–0,9°** | `MenuPainter.cs:66`, `:131` |
| Detalle de miniatura | ~2,2 cm | **~0,6°** | `MenuPainter.cs:270-275` |

Con una pantalla de ~2400 px y ~95° por ojo salen ~12–13 px por grado (antes de la distorsión de
lentes): el texto secundario queda en 8–11 px de alto, en el límite de lo legible, y la distorsión
de los bordes lo empeora. Para mirada con un Cardboard (sin seguimiento ocular, cabeza que tiembla),
objetivos de ~2° son pequeños: el anillo se reinicia si el punto se sale (`UiModel.cs:185-192`).

**Propuestas**
- Tamaño por defecto «Grande» (1,0) o subir el mediano; texto mínimo ~1,3° y objetivos mínimos ~3°.
  Para lograrlo sin ventanas gigantes, menos botones por fila (ver 2.4) y Biblioteca con 6 miniaturas
  por página en vez de 8 cuando el tamaño es grande.
- ✕ de 12–14 cm y con margen.
- En la Biblioteca, los filtros como una fila de 3 + «Más filtros», o un único botón «Filtro: 180°» que
  abre una lista.
- **Impacto** alto · **Esfuerzo** M (layouts + `WindowsTests`).

### 4.2 Mirada y acciones destructivas

- **Hoy**: un único `GazeDwell` de 1,4 s para todo (`UiModel.cs:164`). En la ventana de borrar, «Borrar
  permanentemente» está siempre, junto a «A la papelera» (`Windows.cs:386-389`); los dos en rojo.
  «Salir», «Borrar datos de este video», «Borrar perfil», «Mover» se disparan con una mirada.
- **Propuesta**: para elementos `Danger` (y Salir), mirada **doble** (el botón cambia a «¿Seguro?» y
  hay que volver a sostener) o tiempo 2× con anillo rojo; nunca auto-repetir. Mostrar «Borrar
  permanentemente» solo si no hay papelera, o detrás de «Más opciones».
- **Impacto** alto · **Esfuerzo** S.

### 4.3 Biblioteca: «mira un video para reproducirlo»

- **Hoy**: sostener la mirada en una miniatura la reproduce (`Windows.cs:589`). Mientras recorres 8
  miniaturas leyendo nombres pequeños es fácil quedarte 1,4 s en una.
- **Propuesta**: primera mirada = seleccionar y mostrar detalle grande (nombre completo, duración,
  avance, formato, marcas) con «▶ Reproducir» y «▶ Desde el principio»; segunda = reproducir. Así
  también hay sitio para nombres largos, que hoy se cortan.
- **Impacto** medio-alto · **Esfuerzo** M.

### 4.4 Línea de estado de la barra

- **Hoy**: el subtítulo concatena tiempo, formato, estado del sensor, volumen, «n de m» y fps
  (`Windows.cs:75-77`) y se corta con «…» (`MenuPainter.cs:68`). El estado del sensor
  («Sensor: anti-deriva ✓») ocupa espacio todo el tiempo y casi nunca importa.
- **Propuesta**: `12:03 / 45:10 · 180° 3D · 3 de 27 · 🔀 🔁` y mostrar el sensor solo cuando hay
  problema (brújula perturbada, deriva alta). El tiempo restante («−33:07») es más útil que el total
  en un visor.
- **Impacto** medio · **Esfuerzo** S.

### 4.5 Estados vacíos y errores

- Bien resueltos: Marcas y Cortes vacíos con instrucción (`Windows.cs:312-313`, `:165-166`), Mover sin
  carpetas (`:357-362`), VrBrowser sin favoritos (`Windows.Browser.cs:279-284`), «Buscando videos…»
  en Biblioteca (`Windows.cs:582`).
- Mejorables:
  - Biblioteca sin carpetas dice «Elige carpetas en la lista (fuera del visor)» (`Windows.cs:561`):
    sin acción posible dentro del visor. Al menos un botón «Quitarme el visor: abrir la lista».
  - Error de reproducción: aviso de 4,5 s y salto automático al siguiente a 1,5 s
    (`PlayerActivity.cs:513-532`). Si fallan varios seguidos, la persona ve pasar avisos sin entender.
    Propuesta: ventana de error con nombre, causa en lenguaje claro («este teléfono no tiene decodificador
    para HEVC 10 bit», ya se calcula en Info, `PlayerActivity.Windows.cs:979-980`) y «Siguiente /
    Reintentar / Biblioteca».
  - Lista del teléfono: «No hay videos en esta carpeta» sin sugerir «Incluir subcarpetas» cuando la
    raíz está vacía pero hay subcarpetas (VrCut ya trata ese caso).
- **Impacto** medio · **Esfuerzo** S-M.

### 4.6 Feedback

- Positivo: avisos dentro del visor, anillo de progreso en la retícula, vista previa en la barra,
  ventanas semitransparentes al ajustar formato.
- Falta: confirmación visual al cambiar aleatorio/repetir desde la Biblioteca (solo cambia el
  interruptor), feedback sonoro/háptico opcional al «clic» por mirada (con el teléfono en la cara, un
  clic suave confirma sin tener que leer), y un aviso al llegar al final de la lista con repetir «no»
  (hoy se abre la barra en silencio, `PlayerActivity.cs:494-500`).
- **Impacto** bajo-medio · **Esfuerzo** S.

### 4.7 Pantalla táctil del reproductor

- Barra superior con 13 botones en un `HorizontalScrollView` (`PlayerActivity.cs:649-670`,
  `ButtonRow` `:790-797`): en un teléfono la mitad queda fuera de vista sin indicación de que hay más.
- **El pellizco en vista pantalla cambia el campo de visión del visor**: `ScaleListener` escribe
  `_settings.Fov` (`PlayerActivity.cs:895`), el mismo valor que calibra el QR (`MainActivity.cs:416`)
  y que usa la proyección estéreo (`VrRenderer.cs:427-429`). Hacer zoom sin visor descalibra el visor.
  Propuesta: un zoom propio de la vista pantalla, no guardado en el FOV del visor.
- **Impacto** alto (el segundo punto) · **Esfuerzo** S.

---

## 5. Lista priorizada completa

| Prioridad | Cambio | Sección | Impacto | Esfuerzo |
|---|---|---|---|---|
| 1 | Recentrar a un paso (barra + pulsación larga del botón del visor) | 3.4, 2.1 | alto | S |
| 2 | Barrera para lo destructivo con mirada (Salir, Borrar, Borrar datos/perfil, modo borrar marcas) | 4.2, 1.2, 2.7, 2.3 | alto | S-M |
| 3 | Pellizco en vista pantalla no debe tocar el FOV del visor | 4.7 | alto | S |
| 4 | «Visto» + fecha + historial «Seguir viendo» de varios videos | 3.1, 3.2 | alto | M |
| 5 | Reorganizar la barra del visor (Marcas ◀▶, Recentrar, «⋯ Más»; Info → «Video») y alinear con la barra táctil | 2.4, 2.2, 1.1 | alto | S-M |
| 6 | Legibilidad y objetivos: tamaño grande por defecto, texto ≥1,3°, objetivos ≥3°, ✕ mayor | 4.1 | alto | M |
| 7 | Lista del teléfono = Biblioteca (miniaturas, filtros, orden, carpetas recientes, mover, «Continuar» como botón principal) | 2.9, 2.10 | alto | M-L |
| 8 | Exponer «mirar abajo», paginar carpetas/perfiles/pistas | 2.6 | medio | S |
| 9 | Orden por fecha y filtro «Con cortes» + resumen de cortes pendientes | 3.3, 2.11 | medio | S |
| 10 | VrBrowser: avisos dentro del visor y mismos nombres que VrView | 1.8, 1.6 | medio | S |
| 11 | Biblioteca: seleccionar antes de reproducir, detalle grande | 4.3 | medio-alto | M |
| 12 | Primera vez: asistente de calibración + explicación de controles | 3.7 | medio-alto | M |
| 13 | Formato rápido (rejilla de VrBrowser) | 2.8 | medio | S |
| 14 | Teclado VR compartido para nombrar marcas / renombrar perfiles | 2.5 | medio | M |
| 15 | Velocidad de reproducción y saltos acelerados | 3.5, 3.6 | medio | S |
| 16 | Estilos de interruptor y cerrar/volver unificados | 1.3, 1.4 | medio | S |
| 17 | Ventana de error de reproducción y estado vacío accionable | 4.5, 1.9 | medio | S-M |
| 18 | Línea de estado más útil (restante, sin sensor salvo problema) | 4.4 | medio | S |
| 19 | Deshacer, temporizador, favoritos de video | 3.9–3.11 | medio-bajo | S-M |
| 20 | Iconos coherentes, textos (alemán), README | 1.5, 1.7 | bajo | S |
| 21 | Fotos VR, ajustes de imagen, videos web en VrView | 3.12–3.14 | bajo-medio | M-L |

---

## 6. Top 10 recomendado (en orden)

1. **Recentrar a un paso** en el visor: botón en la barra y pulsación larga del botón del visor.
   Hoy son 3 ventanas o un mando. (alto · S)
2. **Proteger lo destructivo de la mirada**: confirmar «Salir», mirada doble/larga en botones rojos,
   quitar el modo «Borrar: sí» de Marcas/Cortes, confirmar borrar datos y perfiles. (alto · S-M)
3. **Separar el zoom de la vista pantalla del FOV del visor**: hoy el pellizco descalibra el visor.
   (alto · S)
4. **Memoria de lo visto**: marcar «visto» al terminar (en vez de volver a 0), guardar fecha y ofrecer
   «Seguir viendo» con varios videos; arregla también el filtro «Sin ver». (alto · M)
5. **Reordenar la barra del reproductor** en el visor y en táctil con el mismo orden: Marcas ◀ ▶,
   Recentrar, «⋯ Más» para lo raro, e «Info» convertida en «Video» con Mover/Borrar. (alto · S-M)
6. **Legibilidad en VR**: tamaño grande por defecto, texto mínimo ~1,3°, objetivos ~3°, ✕ mayor, menos
   botones por fila. (alto · M)
7. **Unificar la lista del teléfono con la Biblioteca** (miniaturas, filtros, orden, carpetas, mover) y
   hacer «Continuar» el botón principal. (alto · M-L)
8. **Ajustes ocultos y listas cortadas**: interruptor «mirar abajo abre el menú», paginar carpetas (>6),
   perfiles (>4) y pistas (>5). (medio · S)
9. **Orden por fecha y filtro «✂ Con cortes»** con resumen de lo pendiente para VrCut. (medio · S)
10. **VrBrowser coherente**: avisos dentro del visor en lugar de Toast y los mismos nombres de botones
    que VrView y que su propia pantalla de teléfono. (medio · S)
