# SnapNova

App de capturas de pantalla para Windows (C# · .NET 9 · WPF), inspirada en el flujo de Snagit:
capturar → anotar → copiar/guardar.

## Descargar

Instalador para Windows 10/11: [`descargas/SnapNova-1.0-instalador.zip`](descargas/SnapNova-1.0-instalador.zip). Descomprime todo y ejecuta `Instalar.cmd`. No necesita .NET ni permisos de administrador.

## Usar

1. Ejecuta `dist\SnapNova.exe`. Aparece un icono azul en la bandeja del sistema, junto al reloj.
2. Captura:
   - **Impr Pant** o **Ctrl+Shift+S**: seleccionar región (arrastra, ajusta con los tiradores y confirma con Enter; Enter sin región = todo; Esc = cancelar)
   - **Ctrl+Shift+F**: pantalla completa del monitor actual
   - **Ctrl+Alt+R**: grabar video MP4 con sonido (zona, ventana o pantalla completa)
   - **Ctrl+Shift+D**: captura con desplazamiento (como Snagit). Selecciona la zona; aparece un marco rojo y un panel flotante. Desplaza tú con la rueda del ratón (puedes subir y bajar) y pulsa **Detener y guardar** (o Esc). **Auto** desplaza solo hasta el final; **Cancelar** descarta.
   - Clic en el icono de la bandeja: región. Clic derecho: menú (retardo 3 s, abrir imagen, carpeta, salir)
3. La captura se copia sola al portapapeles y se abre el editor.

> Si Windows 11 tiene activado "Usar Impr Pant para abrir Recortes", ese atajo lo toma Windows;
> usa Ctrl+Shift+S o desactívalo en Configuración › Accesibilidad › Teclado.

## Editor

| Herramienta | Tecla | |
|---|---|---|
| Flecha | A | con punta rellena y sombra suave |
| Rectángulo / Elipse | R / E | |
| Resaltador | H | rectángulo semitransparente del color elegido |
| Lápiz | P | trazo libre |
| Texto | T | clic para escribir, Esc para terminar |
| Pasos numerados | S | 1, 2, 3… automáticos |
| Pixelar | B | oculta datos sensibles |
| Recortar | C | |

Ctrl+Z / Ctrl+Y deshacer y rehacer, Ctrl+C copiar, Ctrl+S guardar.
Abajo: **Sombra** y **Borde** se aplican al exportar. **Extraer texto** usa el OCR de Windows y lo copia.

Las capturas se guardan en `Imágenes\SnapNova`. Las preferencias están en `%APPDATA%\SnapNova\settings.json`.

## Novedades 0.2

- **Ventana de inicio** con los modos de captura y las capturas recientes (historial local en `%LOCALAPPDATA%\SnapNova\Historial`, últimas 60). Clic en el icono de la bandeja para abrirla. Con `--tray` arranca solo en la bandeja.
- **Captura inteligente**: al pasar el ratón se resalta la ventana y un clic la elige; arrastrar sigue eligiendo una región. Lupa con coordenadas y color; **C** copia el color (#RRGGBB).
- **Presentación**: fondo degradado, margen, esquinas redondeadas, sombra y borde (panel derecho del editor). La captura se copia píxel a píxel.
- **Ocultar datos sensibles**: detecta con OCR correos, teléfonos, tarjetas, IPs e identificaciones y los pixela.
- **Fijar en pantalla** (Ctrl+Alt+P o botón Fijar): la captura flota encima; arrastrar la mueve, la rueda cambia el tamaño, doble clic la cierra y el clic derecho abre el menú.
- **Copiar texto** (Ctrl+Alt+T): selecciona una zona y su texto va al portapapeles.
- **Foco** (F): oscurece todo menos las zonas marcadas. **Clic derecho** sobre una anotación la elimina.
- Editor rediseñado: barra lateral de herramientas, barra flotante de color y grosor, tema oscuro.

Pruebas rápidas (sin las de desplazamiento): `SnapNova.exe --selftest salida --fast`

## Novedades 0.3

- **Grabar GIF** (Ctrl+Alt+G): graba una zona con el puntero, hasta 60 s; Detener y guardar o Esc. Se guarda en la carpeta de capturas.
- **Seleccionar** (V): mueve cualquier anotación; Supr la borra.
- **Globo de texto** (G) y **sellos** (panel derecho): correcto, incorrecto, atención, destacado, información, duda.
- **Arrastrar**: mantén pulsado el botón y suelta la imagen en WhatsApp, Word, un correo o una carpeta.
- **Después de capturar** (ventana de inicio): abrir en el editor, copiar al portapapeles, guardar automáticamente.

## Novedades 1.0 (ahora se llama SnapNova)

- **Nombre nuevo**: SnapNova. El ejecutable es `SnapNova.exe`; los ajustes y el historial se trasladan solos desde las carpetas del nombre anterior. (La carpeta del proyecto y el espacio de nombres del código siguen llamándose AppShotScreen.)
- **Biblioteca**: todas las capturas del historial (últimas 200); clic marca, doble clic abre; copiar y eliminar.
- **Combinar**: marca dos o más capturas en la Biblioteca y únelas en vertical u horizontal.
- **Lupa** (L): amplía al doble la zona marcada.
- **Tamaño de la imagen**: ancho en píxeles o porcentaje, en el panel derecho del editor.
- **Atajos de teclado** personalizables desde la ventana de inicio.

## Novedades 1.1

- **Iniciar con Windows**: interruptor en la ventana de inicio y en el menú del icono de la bandeja. Usa el mismo acceso directo que el instalador (`SnapNova.lnk` en la carpeta Inicio, con `--tray`), así que nunca arranca dos veces; si la app cambia de carpeta, el acceso directo se corrige solo.
- Copiar texto e imágenes usa la API básica del portapapeles con reintentos: ya no falla cuando AnyViewer u otra app lo tiene abierto un instante.
- `SnapNova.exe --copy imagen.png` copia una imagen al portapapeles desde la línea de comandos.

## Novedades 1.2

- **Un solo editor con bandeja** (como Snagit): las capturas nuevas llegan al editor ya abierto y abajo se ven las recientes. Clic en una miniatura para volver a ella; cada captura conserva sus anotaciones y su deshacer durante la sesión (punto azul = tiene cambios). Ctrl+← / Ctrl+→ para moverse.

## Novedades 1.3

- **Las anotaciones se guardan entre sesiones** (como Snagit): al reabrir una captura desde la bandeja, la Biblioteca o Recientes aparecen sus flechas, textos, pasos, pixelados, foco y recortes, y se pueden seguir editando. La imagen original no se modifica; las ediciones van en `%LOCALAPPDATA%\SnapNova\Historial\ediciones`.

## Novedades 1.4

- **Ajustar la región antes de capturar**: al soltar el ratón (o al hacer clic en una ventana) la región queda marcada con tiradores en las esquinas y los lados. Arrastra un tirador para agrandarla o achicarla, arrastra por dentro para moverla, o usa las flechas (Mayús = 10 px; Ctrl + flechas cambia el tamaño). Confirma con **Capturar**, **Enter** o doble clic dentro; **Rehacer** o clic derecho para elegir otra; **Esc** cancela.
- **Copiar con anotaciones desde el menú contextual**: clic derecho en una miniatura de la bandeja del editor o en una captura de la Biblioteca → *Copiar con anotaciones* (tal como se ve, sin abrirla) o *Copiar original*. El botón Copiar de la Biblioteca también copia con las anotaciones, y sus miniaturas muestran las ediciones guardadas.

## Novedades 1.5

- **Grabar video (MP4)** con **Ctrl+Alt+R**, desde la tarjeta *Grabar video* de la ventana de inicio o desde el menú del icono de la bandeja.
  1. Arrastra una zona, haz clic en una ventana o pulsa **Enter** para la pantalla completa (con varios monitores, el del puntero).
  2. Aparece la barra flotante. Ahí activas o apagas **Sonido del PC**, **Micrófono**, **Cámara** y **Puntero y clics**. Las opciones se recuerdan para la próxima vez.
  3. **Grabar** (o el mismo atajo) hace una cuenta regresiva de 3 s y empieza. Durante la grabación: **Pausa / Seguir**, **Detener** (o el atajo otra vez) y **✕** para descartar. El sonido del PC y el micrófono se pueden silenciar a mitad de la grabación.
  4. Al terminar se abre el video para **reproducirlo y recortar el inicio y el final**. Arrastra los extremos azules de la línea de tiempo, o usa **I** y **O** en la posición actual, y pulsa *Recortar y guardar*. También puedes **copiar el archivo** (para pegarlo en WhatsApp o en un correo), abrir su carpeta o eliminarlo.
- **Puntero y clics**: un círculo amarillo sigue al puntero y cada clic deja una onda (roja para el izquierdo, azul para el derecho).
- **Cámara en un círculo**: tu cámara flota en un círculo dentro de la zona, como en Loom. Arrástralo para moverlo y usa la rueda del ratón para cambiar su tamaño. Sale en el video porque está en la pantalla.
- La barra, la cuenta regresiva y el marco rojo no salen en el video.
- Los videos se guardan en Videos\SnapNova (H.264 + AAC, hasta 4K a 30 fps) y aparecen en la **Biblioteca** junto a las capturas, con la etiqueta VIDEO. Doble clic los abre; clic derecho para copiar, ver en la carpeta o eliminar.
- Usa el codificador de video de Windows (por hardware si la tarjeta lo tiene): no hace falta instalar nada más.

## Novedades 1.5.1

- Al pulsar **Detener** (o el atajo), la barra dice enseguida *Guardando el video…* y el marco rojo desaparece, así ya no parece que se quedó pegada mientras se cierra el archivo.
- Cada grabación anota en %LOCALAPPDATA%\SnapNova\video.log cuánto tardó cada paso al detener, para revisar equipos donde guardar tarde más.

## Desarrollo

```bash
dotnet build src/AppShotScreen
```

Prueba automática (captura, anotaciones, efectos, guardado, portapapeles, OCR):

```bash
src/AppShotScreen/bin/Debug/net9.0-windows10.0.19041.0/SnapNova.exe --selftest salida
```

Publicar un único .exe:

```bash
dotnet publish src/AppShotScreen -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

### Estructura

- `Capture/` — captura de pantalla (GDI, multi-monitor y alta resolución) y ventana de selección de región
- `Editor/` — editor, anotaciones, deshacer/rehacer, exportación y efectos
- `Services/` — atajos globales, ajustes JSON y OCR (`Windows.Media.Ocr`)

### Siguientes pasos

Captura de ventana con resaltado al pasar el ratón, desplazamiento horizontal,
presets guardados (modo + selección + atajo + efectos + destino), edición de video (cortes en medio, texto),
más efectos (bordes rasgados, perspectiva, lupa) y temas de estilos por herramienta.
