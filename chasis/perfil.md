<!-- chasis-kit v41 · perfil del repo · preguntas: v4 -->
# Perfil de `sl4n`

> Respuestas + supuestos vigentes. Lo que no está respondido rige por su supuesto conservador:
> el chasis funciona el día uno sin responder nada, y se vuelve específico pregunta a pregunta.
> Cada sección tiene UNA de `Respuesta` / `Supuesto`, y una `Fuente` que dice de dónde salió:
> `detectado en <ruta>`, `respondido por <quién>, <fecha>` o `supuesto conservador vigente` (en P1,
> también `detectado: setup corrió en <herramienta>`).
> Lo verifica `node scripts/perfil-check.mjs`. Lo que no se sabe se escribe como Supuesto, nunca
> como hueco. El orden en que se pregunta no es el de los números: P12, P13, P1, P10 y después el resto.
> Convergido desde el chasis v18 del 2026-12-04 (prefijo `sl4n-`: una regla de 152 líneas y cuatro
> skills); lo anterior vive en `chasis/legado/2026-12-12/`.
> Confirmado por: Gabriel, 2026-12-12.

## P0 · ¿Cómo se llama el repo?

- **Respuesta:** `sl4n` (GitHub `Syntropysoft/sl4n`; puerto .NET de SyntropyLog sobre `Microsoft.Extensions.Logging`, publica tres paquetes NuGet: `sl4n`, `sl4n.AspNetCore`, `sl4n.Testing`, desde `sl4n.slnx`).
- **Fuente:** detectado en `sl4n.slnx`
- **Habilita:** los títulos de las reglas.

## P1 · ¿Para qué agentes se instala? (Claude Code, Cursor, otro)

- **Respuesta:** Claude Code, y ninguna otra herramienta.
- **Fuente:** respondido por Gabriel, 2026-12-12
- **Habilita:** qué adaptadores se copian y qué reglas se renderizan.

## P2 · ¿Cómo se verifica que una tarea salió bien?

> Comandos (los del CI, un `ffprobe`, un checksum) o, si no hay comando, qué evidencia citada vale
> (URL publicada + fecha, captura, métrica). Se lee del archivo de CI, no se grepea ni se recuerda.

- **Respuesta:** `dotnet build sl4n.slnx -c Release` (`src/` compila con `TreatWarningsAsErrors`: una advertencia de recorte o de doc faltante es rojo) → `dotnet test tests/sl4n.Tests/sl4n.Tests.csproj -c Release` → el smoke AOT (`dotnet publish tests/sl4n.AotSmoke/sl4n.AotSmoke.csproj -c Release -r <rid>` y **ejecutar** el binario), y los del chasis desde la raíz.
  - CI agrega: advisories High/Critical de NuGet en toda la solución, transitivos incluidos (`dotnet list package --vulnerable`, veredicto leído del JSON); `dotnet pack` de los tres con validación de paquete contra `PackageValidationBaselineVersion`, y `scripts/package-validation-canary.sh`, que prueba que esa validación puede dar rojo.
  - Contra lo que se publica: `scripts/package-smoke.sh <rid>` empaqueta los tres, los instala desde un feed local en `samples/sl4n.PackageTest` y ejecuta ese binario AOT (job `package-smoke`). No corre en el `pre-push`: antes de un PR que toque los `.csproj` de `src/`, se corre a mano.
  - Un test verde sobre el código fuente no prueba el binario AOT: un cierre limpio del host crasheaba con `ObjectDisposedException` sólo publicado (comentario en `Sl4nTransportWorker.DisposeAsync`, 1.1.0).
  - Los del chasis: `node scripts/chasis-check.mjs` · `node scripts/contexto-check.mjs` · `node scripts/perfil-check.mjs` · `node scripts/docs-linkcheck.mjs` · `node --test scripts/*.spec.mjs`.
  - Huecos conscientes (2026-12-04, de la regla v18): el smoke del paquete no corre en `publish.yml`, así que lo que sube el tag es un pack aparte, verificado sólo por el CI del commit que el tag marca · la validación de paquete ve sólo lo que rompe contra la baseline · nada chequea que `llms.txt` y el README digan lo que el código hace · `benchmarks.yml` es informativo, nada lo compara con una línea base · `gate_chasis` de `.githooks/_gate.sh` no tiene spec.
- **Fuente:** detectado en `.github/workflows/ci.yml`
- **Habilita:** el gate de salida de toda skill; el `verification-loop` de la regla.

## P3 · ¿Dónde viven las fichas? (la fuente de estado)

- **Respuesta:** `PARITY-ROADMAP.md` (plan por fases, backlog de paridad con la referencia Node, salvedades .NET y el registro de incógnitas) → `CHANGELOG.md` bajo `## [Unreleased]` → las versiones de los `.csproj` de `src/`, en ese orden. La memoria de la sesión no es fuente de estado.
- **Fuente:** detectado en `chasis/legado/2026-12-12/rules/00-chasis-v18.md`
- **Habilita:** `x-plan`, el cierre de `x-dev`, `strategic-compact`.

## P4 · ¿Con qué marca se señala una ficha bloqueada?

- **Supuesto:** la palabra `bloqueada` en la ficha.
- **Fuente:** supuesto conservador vigente (sin responder)
- **Habilita:** el pre-flight de `x-plan`.

## P5 · ¿Rama base y flujo de ramas?

- **Respuesta:** rama base `develop`; `main` es la publicada y sólo se mueve por un PR mergeado desde `develop`, y su tag `v*` es lo que publica a NuGet (`publish.yml`). El trabajo va en una rama que sale de `develop` y vuelve por PR. Nunca se commitea en `main` ni se reescribe historia publicada.
- **Fuente:** detectado en `git branch -a` y `.github/workflows/publish.yml`
- **Habilita:** la sección Git de la regla y la guarda del hook.

## P6 · ¿Cómo se cablean los hooks en este repo?

> Tres formas vistas: `git config core.hooksPath` (config local, no viaja en el clon), husky
> (sólo tras instalar dependencias), o nada (escritos y nunca corridos). Medido, no supuesto.

- **Respuesta:** `git config --local core.hooksPath .githooks` (config local: no viaja en el clon, y en esta máquina desplaza al `core.hooksPath` global entero). `.githooks/pre-commit` corre la guarda de `main` del repo (`refuse_on_main` en `.githooks/_gate.sh`), las redes del kit (`.githooks/chasis-pre-commit --sin-guarda-de-rama`, invocado, no copiado), build y tests; `.githooks/pre-push` corre los checks del chasis sobre todo el árbol, build, tests y el smoke AOT. Los hooks de Claude (`PreCompact`, `Stop` y `PreToolUse`) están en `.claude/settings.json` y corren después de aceptar la confianza de la carpeta.
- **Fuente:** detectado en `git config --local core.hooksPath` y `.githooks/pre-commit`
- **Habilita:** la sección de hooks de la regla; la instalación.

## P7 · ¿Dónde vive la documentación y cuál es su esquema?

> Índice, procesos, fichas, incidencias, decisiones, gotchas, incógnitas. Se deriva de P12.

- **Respuesta:** `docs/` es la bóveda, en inglés, con su índice en `docs/INDEX.md` y los procesos en `docs/PROCESSES/` (versionada desde 2026-12-12; hasta entonces estaba en el `.gitignore`). El backlog, las salvedades .NET y el registro de incógnitas («Unknowns register») siguen en `PARITY-ROADMAP.md`, que es el contrato de paridad del puerto; el estado publicado en `CHANGELOG.md`. `README.md` y `llms.txt` describen el contrato público. `pedidos/` guarda pedidos que llegan de consumidores (stockflow).
- **Fuente:** respondido por Gabriel, 2026-12-12
- **Habilita:** `x-learn`, la sección de docs de la regla, `docs-linkcheck`, `docs-ratchet`.

## P8 · ¿Qué zonas tiene el espacio de trabajo y qué regla manda en cada una?

> Una línea por zona, con la carpeta entre backticks y la regla al lado:
> `src/` — la forma se lee en los archivos, no se supone. El render escribe una regla por zona.

- **Supuesto:** una sola zona (la raíz), sin reglas de zona; la forma «la que se lee en los
  archivos, no se supone». Las invariantes del código (`src/`, `tests/`, `samples/`, `benchmarks/`) son de todo el repo y van en P9.
- **Fuente:** supuesto conservador vigente (sin responder)
- **Habilita:** las reglas de zona; el pre-flight de `x-dev`.

## P9 · ¿Qué invariantes cuestan caro si se violan?

> Dinero, datos, PII, contrato público, publicar sin revisión, borrar originales, licencias. No se
> inventan: salen de incidentes reales, decisiones cerradas o comentarios de review recurrentes.
> Formato: ❌ NEVER … ✅ ALWAYS … — porqué en una línea, fecha si nace de un incidente.

- **Respuesta:** las de todo el repo. `sl4n` es un puerto: SyntropyLog (Node) es la referencia de paridad de la familia.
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
- **Fuente:** detectado en `chasis/legado/2026-12-12/rules/00-chasis-v18.md`
- **Habilita:** la sección de invariantes de la regla; `x-dev`.

## P10 · ¿Qué puede ejecutar el agente?

- **Respuesta:** los gates de P2 (build, tests, smoke AOT, `package-smoke.sh`, el canario de validación, los checks del chasis) y los comandos `dotnet` que no publican (restore, build, test, pack a un directorio local, benchmarks, samples); git local, commit en una rama de trabajo, push de ramas de trabajo y abrir PRs a `develop`. Merge a `develop` o `main`, tags `v*`, `dotnet nuget push` y todo lo que publique a NuGet: prepara, Gabriel aplica.
- **Fuente:** respondido por Gabriel, 2026-12-12
- **Habilita:** toda skill, antes de correr algo que no esté en la lista.

## P11 · ¿Qué se versiona y dónde viven los archivos grandes?

- **Respuesta:** git sólo guarda texto. Los paquetes (`*.nupkg`, `*.snupkg`, `local-feed/`), `bin/`, `obj/` y los artefactos de BenchmarkDotNet se generan y nunca se commitean (`dist/` en disco tiene `.nupkg` viejos, ignorados por patrón). Un binario stageado > 10 MB es rojo del hook.
- **Fuente:** detectado en `.gitignore`
- **Habilita:** `chasis-check`, el hook, `x-dev` al producir un archivo.

## P12 · ¿Para qué se va a usar este espacio?

> Mantener una o N aplicaciones · producir y publicar contenido · automatizaciones y scripts · un
> proceso por computadora que hoy se hace a mano · mixto. Es la primera pregunta: cada respuesta
> trae su esquema de documentación y los packs que habilita.

- **Respuesta:** mantener una aplicación: la librería `sl4n` (.NET 8, Native AOT, tres paquetes NuGet).
- **Fuente:** respondido por Gabriel, 2026-12-12
- **Habilita:** P7, P8, qué packs, qué plantillas, qué gates.

## P13 · ¿Qué convención de organización y numeración ya usás?

> Cómo se nombran y numeran documentos y carpetas (ADR-001, INC-2026-…, claves de Jira, fechas en
> el nombre, nada), dónde está el índice, qué carpetas existen. El kit se adapta antes de proponer:
> no renombra ni renumera nada existente.

- **Respuesta:** la de SyntropyLog, la referencia: `docs/` en inglés, prefijo en mayúscula por tipo (`DESIGN-<tema>.md`, `BUG-<tema>.md`), sin número ni fecha en el nombre; `docs/INDEX.md` y `docs/PROCESSES/` se crean. Lo existente queda donde está y con su nombre: `PARITY-ROADMAP.md` (backlog y registro de incógnitas), `CHANGELOG.md`, `pedidos/PEDIDO-<consumidor>-<tema>.md`.
- **Fuente:** respondido por Gabriel, 2026-12-12
- **Habilita:** P7 y P12 (el esquema se instancia con estos nombres), las plantillas, `x-learn`.

## P14 · ¿Dónde corre la red final?

> El hook corre en la máquina de quien commitea y se saltea con `--no-verify`; la red final es
> la que corre en otra máquina sobre lo que entra a la rama base: GitHub Actions, GitLab CI, un
> runner propio. Respuestas típicas: `GitHub Actions, en cada PR a main`, `GitLab CI`, `no hay`.
> Con CI, `node scripts/chasis-ci.mjs --base origin/<rama base>` corre los gates del chasis con
> trinquete: rojo sólo por lo que la rama rompe, no por lo que ya estaba.

- **Respuesta:** GitHub Actions, en cada push a `main` o `develop` y en cada PR a `main` o `develop` (`.github/workflows/ci.yml`, job `chasis`, con trinquete contra la base).
- **Fuente:** detectado en `.github/workflows/ci.yml`
- **Habilita:** `chasis-ci`, la fila «el commit y la rama base» de la tabla de capas, la red contra `--no-verify`.

## P16 · ¿Cuánto puede costar una ficha?

> El gasto de IA se mide por sesión en tokens (`scripts/costo.mjs`, lo registra el hook `Stop` de
> Claude Code en `.git/chasis/costo.jsonl`; `node scripts/costo.mjs` imprime el informe). El techo
> se escribe en tokens DE SALIDA, que son los caros: `200k tokens`, `1M tokens`. Al superarlo el hook
> avisa una vez por sesión; no bloquea (Q15): la señal es partir la ficha o cerrar lo verificado.
> P15 está reservada para la junta directiva (corte 3).

- **Respuesta:** sin techo — se mide y se informa, nunca avisa ni bloquea.
- **Fuente:** respondido por Gabriel, 2026-12-12
- **Habilita:** el aviso de `costo --registrar`; la línea «Costo» del bloque del perfil.

## P17 · ¿Qué modelo y esfuerzo usa cada fase?

> Lo que decide el modelo no es cuán difícil es la tarea sino **quién atrapa el error**: donde un gate lo
> atrapa, un modelo barato cuesta un reintento; donde nada lo atrapa, cuesta un verde que miente. El
> modelo se cambia entre sesiones o en un fork, nunca a mitad de una conversación: la caché es por
> modelo. Respondela si tu plan o el riesgo del repo (P9) piden otro reparto.

- **Supuesto:** la tabla de esta sección de `chasis/perfil.md` (hipótesis, 2026-12-10): análisis y diseño en Fable `high`, en sesión propia; `dev` y `setup` en una sesión principal Opus con `effort: medium`; `plan` y `learn` en fork con Sonnet `medium`; `review` en fork con el modelo de la sesión `high` (Opus, o el que declare la ficha: el pre-flight de `review` frena si no coincide) y la revisión de la corrección (`x-correccion`) en fork con Sonnet `medium`; las lecturas largas (más de dos o tres archivos, o documentación larga), en un subagente Haiku `low` que devuelve punteros y citas, nunca conclusiones (en Claude, el agente `x-lector`).
- **Fuente:** supuesto conservador vigente (sin responder)
- **Habilita:** el frontmatter de las skills `x-*` (el supuesto hecho ejecutable; si respondés distinto, `perfil-check` F da rojo hasta que edites el frontmatter: no lo reescribe nadie), el agente `x-lector` (la fila «subagente»; F lo compara igual), el inventario de lo que corre aparte (una skill con `context: fork` o un agente sin fila en esta tabla es rojo F: sin fila, nadie controla con qué modelo corre), la línea «Modelo y esfuerzo» del bloque del perfil, el hook `p17-fase` (frena una vez por fase y sesión si la fase corre con otro modelo o esfuerzo; «(sesión)» = el modelo de la sesión, sin `model` en el frontmatter), el informe por fase de `scripts/costo.mjs`.

| Fase | Skill o agente | Modelo | Esfuerzo | Cómo corre |
| :-- | :-- | :-- | :-- | :-- |
| análisis, diseño, la contra de la junta | — | `fable` | `high` | sesión propia |
| implementar | `x-dev` | `opus` (sesión) | `medium` | sesión principal |
| instalar o converger | `x-setup` | `opus` (sesión) | `medium` | sesión principal |
| ficha → prompt de sesión | `x-plan` | `sonnet` | `medium` | fork |
| persistir un hallazgo | `x-learn` | `sonnet` | `medium` | fork |
| revisión independiente | `x-review` | `opus` (sesión) | `high` | fork |
| revisión de la corrección (la segunda mitad de la vuelta) | `x-correccion` | `sonnet` | `medium` | fork |
| leer documentación, explorar | `x-lector` | `haiku` | `low` | subagente |
