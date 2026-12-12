<!-- chasis-kit v41 · GENERADO por node scripts/perfil-check.mjs --render desde chasis/regla/00-siempre.md y chasis/perfil.md. No editar a mano: editá la fuente o el perfil y re-renderizá. -->
# Chasis de tooling — la única regla que entra en toda sesión

Corta a propósito: lo que sólo aplica a una clase de tarea vive en una regla por ruta o en un
procedimiento, con un puntero desde acá. Qué regla entra cuándo:

| Cuando tocás | Entra |
| :--- | :--- |
| `.claude/`, `.cursor/`, `chasis/` | `10-skills` — cómo se escriben skills y se administra el contexto (sólo Claude) |
| tests e incidencias | `20-bug` — Proof-of-Bug: clasificar Bug vs Sugerencia y reproducir en rojo (sólo Claude) |
| una zona del perfil (P8) | `30-zona-<nombre>` — lo que manda en esa carpeta |

Las fases del trabajo son **procedimientos** en `chasis/procedimientos/` (`plan`, `dev`, `learn`,
`review`, `setup`): texto neutro que cualquier IA sigue leyéndolo. En Claude, las skills `/x-<fase>`
son punteros a ese archivo; en otra herramienta, «leé `chasis/procedimientos/<fase>.md` y seguilo».

Si dos reglas chocan, manda la más específica. Si el conflicto es real, se borra una copia y
queda un puntero: dos copias que envejecen por separado son peor que ninguna.

## Los cuatro bucles

1. **verification-loop** — nada se cierra sin correr el gate real del perfil (P2), no una
   simulación. Y el último gate corre contra **lo que se despliega** (imagen, paquete, build
   servido), no contra lo que compila: syntroAuth 2026-09-15 y 2026-12-04, test verde y el
   servicio roto. Sin gate declarado, se dice: «sin gate en el perfil; corrido a mano: <qué>».
2. **eval-harness** — por cada camino feliz, sus modos de falla (concurrencia, timeouts, shapes
   de error, límites) enumerados y probados. Happy-path solo no es cobertura.
3. **strategic-compact** — el estado vive en la fuente de estado del perfil (P3), no en la
   memoria de la sesión. Compactar es seguro cuando nada de valor vive sólo en la conversación.
4. **continuous-learning** — un gotcha no muere con la sesión: el procedimiento `learn` lo clasifica y persiste
   en el nivel correcto. **Lo que es del repo va a la bóveda** (versionada, con gate); en la
   memoria del agente sólo cómo trabaja con esta persona. Un hecho del repo sólo en memoria no
   viaja, no se revisa y no tiene sello.

## Invariantes genéricas — toda skill las respeta

- ❌ NEVER dar por hecha una tarea porque «compila». ✅ ALWAYS correr el gate y pegar el resultado;
  si no pudo correr, decirlo explícito en vez de fingir verde.
- ❌ NEVER aceptar un test verde sobre el código fuente como prueba del artefacto, ni el «SUCCESS»
  de la plataforma como prueba de que anda. ✅ ALWAYS ejercitar lo desplegado con su config real.
- ❌ NEVER afirmar el comportamiento de una API o servicio externo desde una conclusión propia.
  ✅ ALWAYS procedencia citable: doc oficial (`oficial`) o reproducción in-repo (`empírico`); si no,
  `hipótesis` con `TODO: validar` y su fila en el registro de incógnitas, en el mismo commit.
- ❌ NEVER ejecutar lo que la lista blanca del perfil (P10) no cubre. ✅ ALWAYS «prepara, una
  persona aplica» para ambientes, datos reales, plataformas y remotos.

## Gate de salida — cada skill lo copia y lo pega lleno

- [ ] los gates de P2, verdes, con la salida pegada (o «sin gate declarado en el perfil»)
- [ ] el gate contra lo que se despliega, verde (o «no aplica», con el porqué)
- [ ] `node scripts/chasis-check.mjs` · `node scripts/contexto-check.mjs` · `node scripts/perfil-check.mjs` verdes
- [ ] specs viejos revisados: ninguno pasa en verde mintiendo sobre el comportamiento real
- [ ] estado consolidado en la fuente de estado (P3): la ficha en su lugar terminal, o «falta
  revisión» si es de revisión obligatoria (la cierra `review`)
- [ ] procedimiento `learn` corrido, o «nada que persistir» dicho explícito

## Git

- ❌ NEVER mergear ni pushear por iniciativa propia: el agente no mergea ni pushea sin pedido
  explícito, y con pedido sólo a las ramas que permite P5 (por supuesto, a ninguna). Trabajo de
  chasis sin ticket va como `chore:` y se avisa.

<!-- perfil:inicio · generado desde chasis/perfil.md (preguntas: v4) — no editar a mano: editá el perfil y corré node scripts/perfil-check.mjs --render -->
## Lo que este repo responde — perfil de `sl4n`

Confirmado por: Gabriel, 2026-12-12. Lo que «rige supuesto» no lo respondió nadie: el agente lo dice en la primera línea cuando lo usa.

- **Uso del espacio (P12):** mantener una aplicación: la librería `sl4n` (.NET 8, Native AOT, tres paquetes NuGet). _(respondido por Gabriel, 2026-12-12)_
- **Convención de nombres (P13):** la de SyntropyLog, la referencia: `docs/` en inglés, prefijo en mayúscula por tipo (`DESIGN-<tema>.md`, `BUG-<tema>.md`), sin número ni fecha en el nombre; `docs/INDEX.md` y `docs/PROCESSES/` se crean. Lo existente queda donde está y con su nombre: `PARITY-ROADMAP.md` (backlog y registro de incógnitas), `CHANGELOG.md`, `pedidos/PEDIDO-<consumidor>-<tema>.md`. _(respondido por Gabriel, 2026-12-12)_
- **Agentes (P1):** Claude Code, y ninguna otra herramienta. _(respondido por Gabriel, 2026-12-12)_
- **Gates (P2):** `dotnet build sl4n.slnx -c Release` (`src/` compila con `TreatWarningsAsErrors`: una advertencia de recorte o de doc faltante es rojo) → `dotnet test tests/sl4n.Tests/sl4n.Tests.csproj -c Release` → el smoke AOT (`dotnet publish tests/sl4n.AotSmoke/sl4n.AotSmoke.csproj -c Release -r <rid>` y **ejecutar** el binario), y los del chasis desde la raíz. _(detectado en `.github/workflows/ci.yml`)_
  - CI agrega: advisories High/Critical de NuGet en toda la solución, transitivos incluidos (`dotnet list package --vulnerable`, veredicto leído del JSON); `dotnet pack` de los tres con validación de paquete contra `PackageValidationBaselineVersion`, y `scripts/package-validation-canary.sh`, que prueba que esa validación puede dar rojo.
  - Contra lo que se publica: `scripts/package-smoke.sh <rid>` empaqueta los tres, los instala desde un feed local en `samples/sl4n.PackageTest` y ejecuta ese binario AOT (job `package-smoke`). No corre en el `pre-push`: antes de un PR que toque los `.csproj` de `src/`, se corre a mano.
  - Un test verde sobre el código fuente no prueba el binario AOT: un cierre limpio del host crasheaba con `ObjectDisposedException` sólo publicado (comentario en `Sl4nTransportWorker.DisposeAsync`, 1.1.0).
  - Los del chasis: `node scripts/chasis-check.mjs` · `node scripts/contexto-check.mjs` · `node scripts/perfil-check.mjs` · `node scripts/docs-linkcheck.mjs` · `node --test scripts/*.spec.mjs`.
  - Huecos conscientes (2026-12-04, de la regla v18): el smoke del paquete no corre en `publish.yml`, así que lo que sube el tag es un pack aparte, verificado sólo por el CI del commit que el tag marca · la validación de paquete ve sólo lo que rompe contra la baseline · nada chequea que `llms.txt` y el README digan lo que el código hace · `benchmarks.yml` es informativo, nada lo compara con una línea base · `gate_chasis` de `.githooks/_gate.sh` no tiene spec.
- **Fuente de estado (P3):** `PARITY-ROADMAP.md` (plan por fases, backlog de paridad con la referencia Node, salvedades .NET y el registro de incógnitas) → `CHANGELOG.md` bajo `## [Unreleased]` → las versiones de los `.csproj` de `src/`, en ese orden. La memoria de la sesión no es fuente de estado. _(detectado en `chasis/legado/2026-12-12/rules/00-chasis-v18.md`)_ · **marca de bloqueo (P4):** rige supuesto: la palabra `bloqueada` en la ficha.
- **Git (P5):** rama base `develop`; `main` es la publicada y sólo se mueve por un PR mergeado desde `develop`, y su tag `v*` es lo que publica a NuGet (`publish.yml`). El trabajo va en una rama que sale de `develop` y vuelve por PR. Nunca se commitea en `main` ni se reescribe historia publicada. _(detectado en `git branch -a` y `.github/workflows/publish.yml`)_
- **Hooks (P6):** `git config --local core.hooksPath .githooks` (config local: no viaja en el clon, y en esta máquina desplaza al `core.hooksPath` global entero). `.githooks/pre-commit` corre la guarda de `main` del repo (`refuse_on_main` en `.githooks/_gate.sh`), las redes del kit (`.githooks/chasis-pre-commit --sin-guarda-de-rama`, invocado, no copiado), build y tests; `.githooks/pre-push` corre los checks del chasis sobre todo el árbol, build, tests y el smoke AOT. Los hooks de Claude (`PreCompact`, `Stop` y `PreToolUse`) están en `.claude/settings.json` y corren después de aceptar la confianza de la carpeta. _(detectado en `git config --local core.hooksPath` y `.githooks/pre-commit`)_
- **Docs (P7):** `docs/` es la bóveda, en inglés, con su índice en `docs/INDEX.md` y los procesos en `docs/PROCESSES/` (versionada desde 2026-12-12; hasta entonces estaba en el `.gitignore`). El backlog, las salvedades .NET y el registro de incógnitas («Unknowns register») siguen en `PARITY-ROADMAP.md`, que es el contrato de paridad del puerto; el estado publicado en `CHANGELOG.md`. `README.md` y `llms.txt` describen el contrato público. `pedidos/` guarda pedidos que llegan de consumidores (stockflow). _(respondido por Gabriel, 2026-12-12)_
- **Zonas (P8):** rige supuesto: una sola zona (la raíz), sin reglas de zona; la forma «la que se lee en los archivos, no se supone». Las invariantes del código (`src/`, `tests/`, `samples/`, `benchmarks/`) son de todo el repo y van en P9.
- **Invariantes del repo (P9):** las de todo el repo. `sl4n` es un puerto: SyntropyLog (Node) es la referencia de paridad de la familia. _(detectado en `chasis/legado/2026-12-12/rules/00-chasis-v18.md`)_
  - ❌ NEVER decidir una frontera (qué entra, qué se niega a hacer la librería, dónde termina su responsabilidad, qué se borra, qué promete el contrato). ✅ ALWAYS preguntarla: si el «¿por qué así?» es un principio, es de Gabriel; si es una técnica, es del agente.
  - ❌ NEVER romper Native AOT. ✅ ALWAYS sin reflection ni serialización en runtime; source-gen o nada: «NativeAOT-compatible» es la promesa del paquete, y se ejecuta en el CI, no se afirma.
  - ❌ NEVER divergir del modelo de la referencia Node sin registrarlo. ✅ ALWAYS actualizar `PARITY-ROADMAP.md`: es el contrato de paridad del puerto.
  - ❌ NEVER un mecanismo propio para algo que .NET/MEL ya resuelve. ✅ ALWAYS acoplar la feature al punto de extensión estándar (DI keyed, `IOptions`/`IOptionsMonitor`, `Activity`, `TimeProvider`, scopes de MEL); y si el mecanismo no está en runtime, fallback, nunca una excepción (2026-08-22, `82a8f6b`).
  - ❌ NEVER mezclar cálculo y efecto cuando se pueden separar. ✅ ALWAYS la decisión en una función pura y `static` (`Sanitizer.Clean`, `RenderTemplate`, `LevelName`) y el efecto en el borde; se extiende agregando un `ITransport`, no tocando el worker. Límite: el hot path del worker muta buffers reutilizados a propósito (una asignación por entrada) y eso NO se «arregla» (2026-08-22, `462d17b`).
  - ❌ NEVER que un fallo de logging escape al caller ni que una entrada mate al worker. ✅ ALWAYS aislarlo, contarlo en `Sl4nStats` y avisar por `OnLogFailure`: logging never throws.
  - ❌ NEVER publicar un paquete sin los tres en la misma versión, si el cambio los cruza.
  - ❌ NEVER un cambio de API pública sin leer la validación de paquete. ✅ ALWAYS mover `PackageValidationBaselineVersion` a mano a cada versión publicada; si un cambio es aditivo (minor) o interno (patch) se decide leyendo.
  - ❌ NEVER afirmar el comportamiento de MEL, ASP.NET, el runtime o NuGet desde una conclusión propia. ✅ ALWAYS anclarlo a procedencia citable (`oficial`: doc o fuente; `empírico`: un test del repo); si no se puede, es `hipótesis` con `TODO: validar` y su fila en el «Unknowns register» de `PARITY-ROADMAP.md` en el mismo commit.
  - ❌ NEVER una sonda manual como evidencia. ✅ ALWAYS volverla test, o decir «verificado a mano, sin test»; y el contexto que aporta Gabriel («esto ya está en producción», «no cambies esto») se fija con un test cuyo nombre lo enuncia.
- **Qué puedo ejecutar (P10):** los gates de P2 (build, tests, smoke AOT, `package-smoke.sh`, el canario de validación, los checks del chasis) y los comandos `dotnet` que no publican (restore, build, test, pack a un directorio local, benchmarks, samples); git local, commit en una rama de trabajo, push de ramas de trabajo y abrir PRs a `develop`. Merge a `develop` o `main`, tags `v*`, `dotnet nuget push` y todo lo que publique a NuGet: prepara, Gabriel aplica. _(respondido por Gabriel, 2026-12-12)_
- **Versionado y binarios (P11):** git sólo guarda texto. Los paquetes (`*.nupkg`, `*.snupkg`, `local-feed/`), `bin/`, `obj/` y los artefactos de BenchmarkDotNet se generan y nunca se commitean (`dist/` en disco tiene `.nupkg` viejos, ignorados por patrón). Un binario stageado > 10 MB es rojo del hook. _(detectado en `.gitignore`)_
- **Red final (P14):** GitHub Actions, en cada push a `main` o `develop` y en cada PR a `main` o `develop` (`.github/workflows/ci.yml`, job `chasis`, con trinquete contra la base). _(detectado en `.github/workflows/ci.yml`)_
- **Costo (P16):** sin techo — se mide y se informa, nunca avisa ni bloquea. _(respondido por Gabriel, 2026-12-12)_
- **Modelo y esfuerzo por fase (P17):** rige supuesto: la tabla de esta sección de `chasis/perfil.md` (hipótesis, 2026-12-10): análisis y diseño en Fable `high`, en sesión propia; `dev` y `setup` en una sesión principal Opus con `effort: medium`; `plan` y `learn` en fork con Sonnet `medium`; `review` en fork con el modelo de la sesión `high` (Opus, o el que declare la ficha: el pre-flight de `review` frena si no coincide) y la revisión de la corrección (`x-correccion`) en fork con Sonnet `medium`; las lecturas largas (más de dos o tres archivos, o documentación larga), en un subagente Haiku `low` que devuelve punteros y citas, nunca conclusiones (en Claude, el agente `x-lector`). Si la fase no corre así, frená y avisá antes de empezar (en Claude, el hook `p17-fase` lo hace en las fases con skill).

### Capas y huecos conscientes

Un hueco escrito es una decisión; uno sin escribir es un verde que miente (stockflow, 2026-12-03).

| Capa | Gate que la mira |
| :--- | :--- |
| la raíz (una sola zona) | `dotnet build sl4n.slnx -c Release` (`src/` compila con `TreatWarningsAsErrors`: una advertencia de recorte o de doc faltante es rojo) → `dotnet test tests/sl4n.Tests/sl4n.Tests.csproj -c Release` → el smoke AOT (`dotnet publish tests/sl4n.AotSmoke/sl4n.AotSmoke.csproj -c Release -r <rid>` y **ejecutar** el binario), y los del chasis desde la raíz. |
| `.claude/`, `.cursor/`, `.githooks/` | `node scripts/chasis-check.mjs` · `node scripts/contexto-check.mjs` |
| `chasis/` | `node scripts/perfil-check.mjs` |
| el commit y la rama base | hook: las redes de `.githooks/chasis-pre-commit` (P6) · CI: `node scripts/chasis-ci.mjs` en GitHub Actions, en cada push a `main` o `develop` y en cada PR a `main` o `develop` (`.github/workflows/ci.yml`, job `chasis`, con trinquete contra la base). |

- **Huecos:** ninguno declarado por supuesto; los que haya van acá, con fecha.
<!-- perfil:fin -->
