# Pedido de stockflow: copiar el estado del log en el hilo que loguea

> **Estado: hecho en la 1.2.0** (2026-12-04, PR #11 `fix/copy-state-on-logging-thread`). Cada criterio de abajo
> tiene su test: `RequestFinishedLogTests` (un `TestServer` real) y `StateLifetimeTests`. El canal cuenta lo que
> descarta en `Sl4nStatsSnapshot.ChannelDrops`, y lo que falla al armarse en `FailedEntries`. El costo de la copia
> está medido en el CHANGELOG de la 1.2.0. Falta la verificación que hace stockflow de su lado (última sección).

- **Quién lo pide:** stockflow (`Syntropysoft/stockflow`), fichas 029 y 043, 2026-12-04.
- **Versión afectada:** `sl4n` y `sl4n.AspNetCore` 1.1.0.
- **Qué espera stockflow:** una versión nueva que cumpla los criterios de abajo. Hasta entonces, la API de stockflow no
  pasa a usar sl4n (la ficha 029 está frenada).

## El bug

`RawLogEvent` (`src/sl4n/Transport/LogEntry.cs`) guarda `StructuredState` tal cual lo pasa
`Microsoft.Extensions.Logging`: una enumeración que puede ser perezosa. `Sl4nTransportWorker.Build` la recorre recién en
el hilo del worker, cuando el que logueó ya siguió de largo.

Algunos estados leen datos vivos al recorrerse. El de «Request finished» de ASP.NET
(`Microsoft.AspNetCore.Hosting.HostingRequestFinishedLog`, en `Information`) lee el `HttpContext` del pedido. Para cuando
el worker lo recorre, el pedido terminó y Kestrel ya reutilizó ese `HttpContext`.

### Lo que pasa (`empírico`)

Medido en stockflow: API ASP.NET Core en .NET 11, publicada con Native AOT, macOS arm64, con
`Microsoft.AspNetCore` en `Information`. Para reproducirlo alcanza con
`Logging__LogLevel__Microsoft.AspNetCore.Hosting.Diagnostics=Information` y miles de pedidos por segundo contra
cualquier ruta.

1. **El worker muere.** La pila:

   ```
   Unhandled exception. System.NullReferenceException: Object reference not set to an instance of an object.
      at Microsoft.AspNetCore.Http.Features.FeatureReferences`1.UpdateCached[TFeature,TState](TFeature&, TState, Func`2, Int32, Boolean)
      at Microsoft.AspNetCore.Hosting.HostingRequestFinishedLog.get_Item(Int32)
      at Microsoft.AspNetCore.Hosting.HostingRequestFinishedLog.<GetEnumerator>d__13.MoveNext()
      at Sl4n.Sl4nTransportWorker.Build(RawLogEvent&)
      at Sl4n.Sl4nTransportWorker.<RunAsync>d__17.MoveNext()
      ...
      at Sl4n.Sl4nTransportWorker.<DisposeAsync>d__15.MoveNext()
      at Microsoft.Extensions.Hosting.Internal.Host.<DisposeAsync>d__22.MoveNext()
   ```

   El worker solo ataja `ObjectDisposedException`, así que esta excepción termina `RunAsync`:
   - **no se escribe ni una línea más** mientras viva el proceso: de 82.057 pedidos salieron 159 líneas, y en los
     tres escalones siguientes de la escalera, cero;
   - `Sl4nStats` no lo cuenta;
   - al cerrar el host, la excepción sale sin atrapar.

2. **Aparecen 500 en pedidos sanos** (`hipótesis` fuerte, sin validar). En sobrecarga, con sl4n, hubo respuestas 500 con
   `NullReferenceException` adentro del enlace de parámetros que genera ASP.NET (`ResolveFromRouteOrQuery`, en
   `GET /productos`): 2 corridas de 2 con sl4n, ninguna en 5 corridas sin sl4n. Lo probable: el worker toca el
   `HttpContext` reciclado mientras lo usa el pedido siguiente y le rompe el caché de características.

Con `Microsoft.AspNetCore` en `Warning` no pasa nada, y sl4n no le cambia nada a la escalera de stockflow. Pero
cualquier log con un estado así (de ASP.NET o de quien sea) lo dispara.

## El arreglo que eligió Gabriel

- **Copiar el estado en el hilo que loguea,** mientras el pedido vive: los pares clave/valor se copian antes de encolar
  el `RawLogEvent`, y el worker ya no recorre nada perezoso. Esto arregla las dos cosas.
- **Además, como defensa:** ninguna entrada que tire puede matar al worker. Se descarta y se cuenta.
- **Descartado:** atajar la excepción en el worker y nada más. El hilo no muere, pero sigue tocando un `HttpContext`
  reciclado, así que no arregla los 500.

## Lo que tiene que cumplir la versión nueva

- [x] **Test en rojo primero:** un estado que tira o cambia si se recorre después de loguear. Uno propio alcanza; si se
      puede, también uno con un `HttpContext` de ASP.NET reciclado.
- [x] **El worker sigue vivo:** con ese estado, escribe las líneas siguientes.
- [x] **Ninguna entrada mata al worker:** una que tira se descarta y se cuenta en `Sl4nStats`.
- [x] **El canal cuenta lo que descarta por el tope:** hoy no lo cuenta (el «known gap» del `llms.txt`). En stockflow,
      20.000 líneas seguidas salieron 5.141 y `DroppedEntries` quedó en 0.
- [x] **El costo de la copia, medido** en el benchmark del repo: bytes y ns por línea, contra los 494 B y 490 ns de la
      1.1.0 que dice el README.
- [x] `llms.txt`, README y CHANGELOG al día; publicación AOT sin advertencias de recorte.

## Cómo lo verifica stockflow después

Con la versión nueva fijada en sus `.csproj`:

- **El hilo sigue escribiendo:** con `Microsoft.AspNetCore.Hosting.Diagnostics` en `Information`, en carga y en
  sobrecarga, las líneas escritas crecen en cada escalón.
- **Ningún 500:** la sobrecarga del escenario `catalogo` no da ninguno. Eso valida la hipótesis del `HttpContext`
  reciclado.
- **No corta antes:** la escalera no corta antes que sin sl4n.

Después de eso, la ficha 029 de stockflow se cierra.
