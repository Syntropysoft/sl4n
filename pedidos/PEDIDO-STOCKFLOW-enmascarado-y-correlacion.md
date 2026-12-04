# Pedido de stockflow: el enmascarado por defecto, el orden de las reglas, el largo de `FullMask` y el id que llega

> **Estado: hecho en la 1.3.0** (2026-12-04, PR #14 `fix/masking-parity-and-inbound-cap`). Los tests están en
> `MaskingParityTests`, `MaskingEngineTests` y `Sl4nContextTests`. Dos puntos se resolvieron distinto de lo
> propuesto, y cada uno lo dice abajo, en su criterio: el 2 (sin reglas propias la salida sí cambia) y el 3
> (`FullMask` no cambia; entra `Redact`). De «Además, más chicos», `AddSl4n(IConfiguration)` con AOT y la idea de
> saltear la copia del estado quedaron como ítems abiertos en `PARITY-ROADMAP.md`. Falta la verificación que hace
> stockflow de su lado (última sección).

- **Quién lo pide:** stockflow (`Syntropysoft/stockflow`), ficha 029, 2026-12-04.
- **Versión revisada:** `sl4n` y `sl4n.AspNetCore` 1.2.0 (el código del tag `v1.2.0`). Los números medidos son de la
  1.1.0; el código de esas partes no cambió en la 1.2.0.
- **Qué espera stockflow:** nada bloqueante. Stockflow ya esquiva las cuatro cosas desde su configuración (sin las
  reglas por defecto, dos listas propias, id generado por la API). El pedido es para quien instale sl4n con la
  configuración por defecto, que hoy queda expuesto sin enterarse.

Van por orden de gravedad.

## 1. Las reglas por defecto comparan el nombre exacto

### Lo que pasa

Las reglas de `src/sl4n/Masking/MaskingPatterns.cs` están ancladas: `^(token|key|auth|jwt|bearer)$`,
`^(password|pass|pwd|secret)$`, `^(email|mail)$`, `^(phone|mobile|tel)$` y las demás. Solo enmascaran un campo que se
llama exactamente así.

Medido en stockflow con la 1.1.0 (`empírico`, Native AOT, .NET 11, configuración por defecto):

| Campo | Sale |
| :--- | :--- |
| `token`, `Token`, `Email` | enmascarado |
| `RefreshToken`, `refresh_token`, `AccessToken`, `access_token`, `ClaveTokens`, `Nickname` | **en claro** |

Los nombres compuestos son justamente los que usa casi todo el mundo para un token de OAuth. El README dice que el
email se enmascara «automáticamente», y quien lee eso supone lo mismo para los tokens.

### Lo que se propone

- Que las reglas por defecto busquen el término **dentro** del nombre (sin `^…$`), como hace stockflow con las suyas:
  `(?i)(token|secret|pass|pwd|key|auth|jwt|bearer|card|ssn)`, y lo mismo con las de comprador.
- Es un cambio de comportamiento: se enmascaran más campos que antes (`Monkey` contiene `key`). Va en la línea de
  «fail-safe, over-mask» que ya sigue sl4n, pero merece su nota en el CHANGELOG. Si preferís no cambiar lo que ya
  hay, una alternativa es una opción para elegir entre nombre exacto y contenido, con «contiene» por defecto en la
  versión mayor siguiente.

### Criterios

- [x] Con la configuración por defecto, `RefreshToken`, `refresh_token`, `AccessToken`, `access_token` y
      `ClientSecret` salen enmascarados (test).
- [x] `Codigo`, `Sku` y `Cliente` siguen en claro (test: el cambio no tapa todo).
- [x] El README dice qué tapan las reglas por defecto, con un ejemplo de nombre compuesto.

## 2. Las reglas propias no pueden ganarles a las de sl4n

### Lo que pasa

`MaskingEngine.Create` carga primero las reglas por defecto y después las de `MaskingConfig.Rules`; gana la primera
que coincide (`src/sl4n/Masking/MaskingEngine.cs`, línea 57). Una regla propia nunca reemplaza a una por defecto.

Medido en stockflow con la 1.1.0 (`empírico`): con una regla propia `phone` en `FullMask`, un `Phone` de 10 caracteres
salía `******4444` (lo deja la regla por defecto), y un `Email`, `a*a@example.com`. Para tapar el teléfono entero
stockflow tuvo que apagar todas las reglas por defecto (`EnableDefaultRules = false`) y reescribirlas en sus dos
listas.

### Lo que se propone

- Evaluar primero las reglas propias y después las por defecto: quien escribe una regla está diciendo qué quiere para
  ese campo. Es el orden habitual (la configuración explícita gana a la de fábrica).
- Si no se quiere cambiar el orden, una opción en `MaskingConfig` (por ejemplo, `CustomRulesFirst`).

### Criterios

- [x] Con las reglas por defecto prendidas y una propia `(?i)phone` en `FullMask`, `Phone = "1155554444"` sale
      `**********` (test).
- [x] Sin reglas propias, el resultado es igual que hoy (test). — **Distinto:** no es igual, a propósito. El punto 1
      cambió las reglas por defecto (tapan más campos, las credenciales salen `[REDACTED]`); el orden en sí no cambia
      nada sin reglas propias. Ver «Migrating» de la 1.3.0 en el CHANGELOG.
- [x] `llms.txt` y README dicen el orden.

## 3. `FullMask` deja ver el largo

### Lo que pasa

`MaskingRule` pone un asterisco por carácter: `MaskingStrategy.FullMask => new string('*', value.Length)`
(`src/sl4n/Masking/MaskingRule.cs`, línea 33). El largo de un token, una clave o un documento ya es información: dice
de qué tipo es (un JWT, un token opaco de un proveedor, un DNI contra un pasaporte).

### Lo que se propone

- Que `FullMask` escriba siempre lo mismo (por ejemplo, `********` o `[REDACTED]`, que ya usa sl4n cuando el regex se
  pasa de tiempo). O una estrategia nueva y `FullMask` como está, si se prefiere no cambiarlo.

### Criterios

- [x] Dos valores de largo distinto bajo una regla `FullMask` salen iguales (test). — **Distinto:** se tomó la segunda
      opción. `FullMask` sigue con un `*` por carácter (`FullMask_OnACustomRule_StillMasksOneAsteriskPerCharacter`), y
      entra `MaskingStrategy.Redact`, que escribe `[REDACTED]` sea cual sea el largo
      (`RedactStrategy_OnACustomRule_HidesTheLength`). Las reglas de credenciales por defecto usan `Redact`.

## 4. El id de correlación que llega no tiene tope de largo

### Lo que pasa

Con `Inbound` configurado, `Sl4nContext.ExtractInbound` toma el valor del encabezado tal cual
(`src/sl4n/Core/Sl4nContext.cs`, línea 58). Medido en stockflow con la 1.1.0 (`empírico`): se le sacan los
caracteres de control y ANSI, pero 8.000 caracteres mandados en `X-Correlation-Id` terminaron como 8.007 en **cada
línea** del pedido. Quien llama puede inflar los logs de otro servicio a voluntad, con un solo encabezado por pedido.

Stockflow no usa `Inbound`: la API genera su id y descarta el que llega.

### Lo que se propone

- Un largo máximo para lo que entra por `Inbound` (por ejemplo, 128), configurable. Lo que se pasa se descarta y se
  genera uno, si hay `AutoGenerate` para ese campo; cortarlo dejaría un id que no coincide con el de quien llamó.
- Opcional: validar el formato (un patrón por campo).

### Criterios

- [x] Un `X-Correlation-Id` de 8.000 caracteres no aparece en ninguna línea; con `AutoGenerate` se usa uno generado
      (test).
- [x] Uno de 36 caracteres (un UUID) se toma como hasta ahora (test).

## Además, más chicos

- **`AddSl4n(IConfiguration)` no sirve con Native AOT.** Lleva `[RequiresUnreferencedCode]` y `[RequiresDynamicCode]`
  (`src/sl4n/Sl4nServiceCollectionExtensions.cs`, línea 19), y en un proyecto con las advertencias de recorte como
  error no compila (IL2026, IL3050; medido en stockflow con la 1.1.0). El generador de código de .NET para leer
  configuración (`EnableConfigurationBindingGenerator`) podría hacerlo compatible, y sl4n dice ser apto para AOT.
  No es urgente: la sobrecarga con `Action<Sl4nConfig>` anda.
- **Idea sin medir: el costo de la copia del estado.** La 1.2.0 pasó de 601 B y 285 ns a 827 B y 333 ns por línea
  (`ComparativeBenchmark` del CHANGELOG). Si se pudiera saber que un estado no lee datos vivos (por ejemplo, el que
  genera `[LoggerMessage]`), se podría saltear la copia. No sé si se puede distinguir de forma confiable; si no se
  puede, la copia siempre es lo correcto.

## Cómo lo verifica stockflow después

Con la versión nueva fijada en sus `.csproj`:

- Los tests de `LogsTests` siguen en verde con la configuración de stockflow (sin las reglas por defecto).
- Se prueba prender las reglas por defecto: si con los puntos 1 y 2 resueltos el resultado es el mismo, stockflow
  puede volver a usarlas y achicar sus listas propias.
- El punto 3 cambia lo que esperan sus tests de teléfono (`**********`): se ajusta el test al valor nuevo.
