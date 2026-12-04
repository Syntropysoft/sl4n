# Chasis de tooling `sl4n` (capa siempre-cargada)

> Esta es la ÚNICA pieza del chasis que se carga en toda sesión — por eso es corta y todo lo que
> solo aplica a una clase de tarea vive en archivo propio con un puntero. NO agregues nada que no
> cambie una decisión del agente. Instalado desde la versión 18 del kit el 2026-12-04, prefijo
> `sl4n-`. Reemplaza a la ficha que leían las `/sl-*` de nivel usuario: esas skills son del port de
> Node (pnpm, Rust, changesets) y en este repo ya no aplican — acá se usan las `/sl4n-*`.

Puerto .NET de SyntropyLog, sobre `Microsoft.Extensions.Logging`. Publica tres paquetes NuGet
(`sl4n`, `sl4n.AspNetCore`, `sl4n.Testing`) desde la solución `sl4n.slnx`.

---

## 0. Cómo se trabaja acá (aplica antes que cualquier otra cosa)

- **La frontera es del usuario, el código es del agente.** Alcance, límites y fronteras — qué entra
  y qué no, qué se niega a hacer la librería, dónde termina su responsabilidad, qué se borra, qué
  promete el contrato — **se preguntan**. La implementación, los nombres, la estructura, los tests
  y la verificación se hacen, no se consultan.
- **El tell, porque una decisión de frontera casi nunca parece una.** Si la respuesta a *"¿por qué
  así?"* es un **principio**, saliste del código y estás moviendo un límite → preguntá. Si es una
  **técnica**, decidí y seguí. *"Uso un Map porque el lookup es O(1)"* → técnica.
  *"Devuelvo `null` porque no adivinamos"* → principio.
- ❌ NEVER meter código sin análisis previo. Si algo no queda claro, **se pregunta** — no se elige
  la interpretación más razonable y se sigue.
- ✅ ALWAYS **el contexto que aporta el usuario se convierte en test**, no en doc: un hecho de
  comportamiento (*"esto ya está en producción"*, *"no cambies esto"*) se fija con un test cuyo
  **nombre** lo enuncia. Un doc se lee si alguien lo busca; un test falla cuando alguien lo contradice.
- ❌ NEVER afirmar una negación ("no existe X") sin decir **dónde** se buscó.
- ❌ NEVER borrar porque el archivo destino existe. ✅ ALWAYS comparar **contenido**.
- ❌ NEVER una sonda manual como evidencia: o se vuelve test, o se dice "verificado a mano, sin test".

## 1–2. Anatomía y formato de skills

→ **`.claude/authoring-skills.md`**. Leerlo antes de crear o editar una skill.
No hace falta para ninguna otra tarea.

## 3. Los 4 bucles de valor

### 3.1 `verification-loop` — nada se cierra sin verificar
Toda tarea termina ejecutando el **gate real** (el de `.github/workflows/ci.yml`), no una simulación:
`dotnet build sl4n.slnx -c Release` → `dotnet test tests/sl4n.Tests/sl4n.Tests.csproj -c Release`
→ el smoke AOT (`dotnet publish tests/sl4n.AotSmoke/sl4n.AotSmoke.csproj -c Release -r <rid>` y
**ejecutar** el binario). `src/` compila con `TreatWarningsAsErrors`: una advertencia de recorte o
de doc faltante es rojo en el build.
❌ NEVER dar por hecha una tarea porque "compila" — el smoke AOT es un paso aparte y es el que
atrapa lo que el build no ve. ✅ ALWAYS si un gate no corrió, decirlo explícito — no fingir verde.

El último gate corre contra **lo que se publica**. El smoke AOT ejecuta un consumidor real con
`PublishAot` contra `src/sl4n` por `ProjectReference`; el smoke del paquete
(`scripts/package-smoke.sh`, job `package-smoke` del CI) empaqueta los tres, los instala desde un
feed local en `samples/sl4n.PackageTest` y ejecuta ese binario AOT. El segundo no corre en el
`pre-push`: antes de un PR que toque los `.csproj` de `src/`, correrlo a mano.
❌ NEVER aceptar un test verde sobre el código fuente como prueba del binario AOT. ✅ ALWAYS el
binario publicado y ejecutado — así se encontró que un cierre limpio del host crasheaba con
`ObjectDisposedException` (comentario en `Sl4nTransportWorker.DisposeAsync`, 1.1.0).

### 3.2 `eval-harness` — el fail-path es el entregable
Por cada camino feliz nuevo, enumerar y probar sus modos de falla: concurrencia, el estado de MEL
recorrido fuera del hilo que loguea, transports que tiran, canal lleno, cierre del host a mitad.
Happy-path solo no cuenta como cobertura.

### 3.3 `strategic-compact` — comprimir sin perder el hilo
En tareas largas, consolidar el estado en un punto de control legible ANTES de que el contexto se
sature. La fuente de verdad del estado es `PARITY-ROADMAP.md` → `CHANGELOG.md` → los `.csproj` de
`src/`, no la memoria de la sesión. `docs/` está en el `.gitignore`: lo que se escriba ahí no existe
para nadie más.

### 3.4 `continuous-learning` — lo aprendido se persiste
Un gotcha no trivial no muere con la sesión. El motor es **`/sl4n-learn`**: clasifica el hallazgo y
lo persiste en el nivel correcto — ítem accionable / memoria local / test que lo fija / salvedad
cerrada — con la regla de maduración: NO todo se guarda.

## 4. Invariantes de `sl4n` que TODA skill debe respetar

- ❌ NEVER romper Native AOT. ✅ ALWAYS sin reflection ni serialización en runtime; source-gen o
  nada — "NativeAOT-compatible" es la promesa del paquete, y se ejecuta en el CI, no se afirma.
- ❌ NEVER divergir del modelo de la referencia Node sin registrarlo. ✅ ALWAYS actualizar
  `PARITY-ROADMAP.md`: es el contrato de paridad de este puerto.
- ❌ NEVER introducir un mecanismo propio para algo que .NET/MEL ya resuelve. ✅ ALWAYS acoplar la
  feature al punto de extensión estándar — DI keyed, `IOptions`/`IOptionsMonitor`, `Activity`,
  `TimeProvider`, scopes de MEL — para que se configure desde donde el usuario ya configura; y si
  el mecanismo no está en runtime, fallback, nunca una excepción (2026-08-22, `82a8f6b`).
- ❌ NEVER mezclar cálculo y efecto cuando se pueden separar. ✅ ALWAYS la **decisión** en una
  función pura y `static` (`Sanitizer.Clean`, `RenderTemplate`, `LevelName`) y el **efecto** en el
  borde que la llama; guard clauses primero, sin `else`; se extiende agregando un `ITransport`, no
  tocando el worker. **Límite:** el hot path del worker muta buffers reutilizados a propósito (una
  asignación por entrada, por millones de entradas) y eso NO se "arregla" (2026-08-22, `462d17b`).
- ❌ NEVER que un fallo de logging escape al caller ni que una entrada mate al worker. ✅ ALWAYS
  aislarlo, contarlo en `Sl4nStats` y avisar por `OnLogFailure` — "logging never throws" es de la
  familia, no solo del Node.
- ❌ NEVER publicar un paquete sin los tres en la misma versión, si el cambio los cruza.
- ❌ NEVER commitear sobre `main`. ✅ ALWAYS `develop`; `main` se mueve solo por PR mergeado, y su
  tag `v*` es lo que publica a NuGet (2026-08-23, `dfaa99c`).
- ❌ NEVER afirmar el comportamiento de MEL, ASP.NET, el runtime o NuGet como hecho desde una
  conclusión propia. ✅ ALWAYS anclarlo a procedencia citable — doc oficial o fuente
  (`oficial`) o reproducción propia en un test del repo (`empírico`); si no se puede validar, es
  `hipótesis` con `TODO: validar` **y su fila en el registro de incógnitas de `PARITY-ROADMAP.md`
  («Unknowns register») en el mismo commit** — el TODO es el ancla, el registro es el índice.

## 5. Gate de salida (copiar en cada skill)

```
- [ ] dotnet build sl4n.slnx -c Release .................... verde, cero advertencias
- [ ] dotnet test tests/sl4n.Tests/sl4n.Tests.csproj -c Release  verde
- [ ] smoke AOT: publish + ejecutar el binario ............. verde (lo corre .githooks/pre-push)
- [ ] scripts/package-smoke.sh ............................. verde (los `.nupkg` instalados y ejecutados con AOT; lo corre el CI)
- [ ] node scripts/chasis-check.mjs ........................ verde (protege `.claude/` y `.githooks/`)
- [ ] node scripts/contexto-check.mjs ...................... verde (esta regla no cita nada que el repo no tenga)
- [ ] specs viejos revisados: ningún test pasa en verde mintiendo sobre el comportamiento real
- [ ] estado consolidado en PARITY-ROADMAP.md y CHANGELOG.md (`## [Unreleased]`); llms.txt si cambió el contrato
- [ ] continuous-learning: ¿la sesión dejó un aprendizaje no trivial? → /sl4n-learn antes de cerrar
      (o declarar "nada que persistir")
```

> **Ritual de cierre (obligatorio):** el último ítem no es opcional. Si un gate de esta lista no
> pudo correr, se dice explícito — no se finge verde.

## 5.1 Capas y huecos conscientes

Qué gate mira cada capa del repo, y lo que ninguno mira dicho en voz alta: un hueco escrito es una
decisión; uno sin escribir es un verde que miente.

| Capa | Gate que la mira |
| :--- | :--- |
| `src/` y `tests/` | CI (`ci.yml`): build, tests y smoke AOT en linux-x64 · pack con validación de paquete (`EnablePackageValidation`): un cambio que rompe la API contra `PackageValidationBaselineVersion` es rojo, y `scripts/package-validation-canary.sh` prueba que puede serlo · advisories High/Critical de NuGet en toda la solución, transitivos incluidos (`dotnet list package --vulnerable`) · `.githooks/pre-commit`: build y tests · `.githooks/pre-push`: build, tests y smoke AOT |
| `benchmarks/` | se compila con la solución; el paso de advisories del CI lo cubre igual que a `src/`; `benchmarks.yml` corre en push a `main`, informativo, nada lo compara contra una línea base |
| `.claude/`, `.githooks/` y `scripts/` | CI (job `chasis`): `node scripts/chasis-check.mjs`, `node scripts/contexto-check.mjs` y los specs de los dos y de las redes del `pre-commit` · `.githooks/pre-commit`: las redes del kit (`.githooks/chasis-pre-commit`, invocadas, no copiadas) · `.githooks/pre-push`: los dos checks sobre todo el árbol (`gate_chasis` en `.githooks/_gate.sh`) |
| `README.md`, `llms.txt`, `CHANGELOG.md`, `PARITY-ROADMAP.md` | nada |
| los `.nupkg` | CI (job `package-smoke`): `scripts/package-smoke.sh` los empaqueta, los instala desde un feed local en un consumidor limpio y ejecuta su binario AOT · `publish.yml` los empaqueta con el tag `v*` y los sube |

- **Huecos (2026-12-04):** el smoke del paquete no corre en `publish.yml`: lo que sube el tag
  es un pack aparte, verificado solo por el CI del commit que el tag marca · la validación de
  paquete ve solo lo que rompe contra la baseline: si un cambio es aditivo (minor) o interno
  (patch) se decide leyendo, y la baseline se mueve a mano a cada versión publicada · nada
  chequea que `llms.txt` y el README digan lo que el código hace ·
  `docs/` está en el `.gitignore` · `gate_chasis` (los checks del `pre-push`) es del repo y no tiene
  spec: si dejara de traducir el código 1 a bloqueo, nada lo diría.
- **El hook se cablea por máquina:** `git config core.hooksPath .githooks` no viaja en el clon, y
  en una máquina con `core.hooksPath` global lo desactiva entero: la guarda de `main` del global
  vive reimplementada en `.githooks/_gate.sh`.

## 6. Proof-of-Bug — clasificar Bug vs Sugerencia

→ **`.claude/proof-of-bug.md`**. El filtro por impacto observable y la regla de evidencia
ejecutable. Lo referencian las skills que reportan o reproducen hallazgos, en el punto de uso.

## 7. Ingeniería de contexto

→ **`.claude/contexto-agente.md`**. Leerlo al auditar o reestructurar capas de contexto (rules,
skills, memoria, compactación): los 4 criterios de auditoría, el filtro de restricciones y las
reglas de caché/compactación. No hace falta para ninguna otra tarea.
