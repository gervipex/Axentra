# Axentra

Aplicación de mantenimiento para Windows 11. Sin cuentas y sin enviar datos.

**[Descargar el instalador](https://github.com/gervipex/Axentra/releases/latest/download/Instalar-Axentra.exe)** (no pide permisos de administrador) o **[solo el programa](https://github.com/gervipex/Axentra/releases/latest/download/Axentra.exe)**, que funciona sin instalar.

| Sección | Qué hace |
|---|---|
| Inicio | Revisión rápida del PC, piezas del equipo y lo que más consume |
| Rendimiento | Procesador por núcleo, memoria, red y discos en directo, plan de energía, efectos visuales, optimizar disco y reparar archivos de Windows |
| Procesos | Procesador, memoria, disco e hilos de cada proceso; permite finalizar los que no son esenciales |
| Limpieza | Analiza y borra temporales, cachés, informes de errores, restos de Windows Update y papelera |
| Privacidad | 26 ajustes contra la telemetría y la publicidad, que se pueden deshacer uno a uno |
| Aplicaciones | Desinstala programas y apps de Windows y busca carpetas sobrantes |
| Arranque | Elige qué programas se abren con Windows |
| Apariencia | Dock, barra superior y pantalla de apps al estilo Mac, modo claro u oscuro y fondos |
| Lanzador | Abre tus programas y carpetas favoritos |
| Teclado | Cambia o desactiva teclas y quita avisos |
| Ajustes | Tema claro u oscuro, actualizaciones, punto de restauración y deshacer cambios |

## Seguridad

- Antes de cambiar un ajuste se guarda su valor original en `%LocalAppData%\Axentra`. **Ajustes > Deshacer ajustes** los devuelve.
- La limpieza respeta los temporales de las últimas 24 horas, no sigue enlaces y salta los archivos en uso.
- Las carpetas sobrantes nunca vienen marcadas y van a la papelera.
- Se abre sin permisos de administrador; solo los pide si quieres cambiar algo que los necesita.

## Compilar

Con el [SDK de .NET 10](https://dotnet.microsoft.com/download):

```powershell
dotnet run --project tests/Axentra.Tests   # pruebas
./publicar.ps1                             # crea dist/Axentra/Axentra.exe
```

`Axentra.exe --software` evita la tarjeta gráfica si la ventana sale en negro.

`src/Axentra.Core` contiene la lógica y `src/Axentra` la interfaz (Avalonia).

## Publicar una versión

Cambia `Version` en `Directory.Build.props` y súbelo a `main`. GitHub pasa las pruebas, crea `Axentra.exe` y publica la versión si todavía no existe. Las apps instaladas avisan al abrirse.
