---
name: sl4n-learn
description: Ritual de cierre de sl4n — persistir el aprendizaje de la sesión en el nivel correcto. Dispara con "/sl4n-learn", "guardá esto", "esto es un gotcha", "anotá el aprendizaje", "cerremos la sesión", o al terminar una tarea que dejó un hallazgo no trivial. Clasifica (ítem del roadmap / memoria local / test que lo fija / salvedad cerrada, más el cruce con llms.txt). NO todo se guarda.
argument-hint: "[hallazgo en una oración — opcional]"
---

# /sl4n-learn — persistir el aprendizaje en el nivel correcto

Encarna el bucle `continuous-learning` (chasis §3.4): un gotcha no trivial **no muere con la
sesión**. Su valor está en **no guardar todo**: cada nivel tiene una barrera distinta, y
equivocarse de nivel es peor que no escribir nada.

## Cuándo usar / Cuándo NO
- ✅ Al cerrar una tarea que dejó un aprendizaje no trivial: una trampa de MEL o de ASP.NET, un modo
  de falla del worker, algo que el AOT rompe y el build no ve, un hueco del tooling.
- ❌ NO para lo que el repo **ya registra** solo (estructura, `git log`, CHANGELOG vigente).
- ❌ NO para lo que **solo importa a esta conversación**.

## Pre-flight (checklist bloqueante)
- [ ] El hallazgo en **una oración**: *"X se comporta como Y, y lo intuitivo (Z) está mal porque W"*.
  Si no sale, no hay nada que persistir — decirlo y frenar.
- [ ] Dedup: buscar el término en `PARITY-ROADMAP.md`, `llms.txt`, `CHANGELOG.md`, los nombres de
  los tests (`tests/sl4n.Tests/`) y el índice de memoria. Si ya existe, **se actualiza ese**.

## Clasificación — decidí ANTES de escribir

Primer corte: **¿es accionable o es un saber?** Si hay algo que *hacer* (bug, cobertura que falta,
gap de paridad) → **ítem `- [ ]` en `PARITY-ROADMAP.md`**, en la sección que corresponde,
clasificado Bug o Sugerencia con `.claude/proof-of-bug.md`, con su fail-path escrito. NO va a memoria.
Si es un *saber*, elegí nivel por durabilidad:

| Nivel | Destino | Para qué | Editable |
| :---: | :--- | :--- | :--- |
| 1 | memoria local del agente | atajos, config de esta máquina, reglas **aún en discusión** | sí, libre |
| 2 | un **test** cuyo nombre enuncia la trampa (chasis §0) | trampa técnica estable del repo | sí |
| 3 | `PARITY-ROADMAP.md`, «.NET salvedades» | decisión **cerrada**: una diferencia intencional con Node | ❌ se agrega, no se reescribe |

Cruce, no reemplazo: **¿cambia lo que un agente consumidor necesita saber para escribir código
correcto contra sl4n?** → además `llms.txt`.

> En este repo un gotcha **no** va a un `.md` de trampas: el chasis §0 dice que el contexto se fija
> con un test, y `docs/` está en el `.gitignore`. Si la trampa no se puede testear (es de proceso o
> de máquina), es Nivel 1 o una invariante nueva del chasis §4 — esta última, propuesta al usuario.

> Heurística: *¿puede cambiar la semana que viene?* → Nivel 1. *¿Es una trampa técnica estable?* →
> Nivel 2. *¿Decisión tomada y cerrada?* → Nivel 3, y aun así proponerla y confirmarla con el usuario.

## Procedencia — comportamiento de terceros
Un claim sobre MEL, ASP.NET, el runtime o NuGet NO se persiste como hecho sin procedencia:
`oficial` (doc o fuente: URL + fecha, o `símbolo@versión`) / `empírico` (test propio en el repo) /
`hipótesis` (etiquetada + `TODO: validar` **+ su fila en «Unknowns register» de `PARITY-ROADMAP.md`
en el mismo commit**). La procedencia va junto al hecho.

## Workflow
1. Formular (pre-flight). 2. Clasificar con la tabla. 3. Dedup. 4. Escribir en el destino, en el
estilo que ya tiene ese archivo — nunca un link desde un archivo versionado a la memoria local.
5. Reportar en una línea qué nivel se eligió y por qué — o "nada que persistir", que es un
resultado válido y mejor que un registro de más.

## Gate de salida (obligatorio)
```
- [ ] hallazgo en 1 oración (o reportado "nada que persistir")
- [ ] clasificado con justificación de 1 línea; accionable → ítem del roadmap, no memoria
- [ ] dedup verificado; si existía, se actualizó
- [ ] Nivel 2 = un test con nombre que enuncia la trampa, en verde
- [ ] cruce con llms.txt evaluado (aplicado o descartado explícitamente)
- [ ] claim externo con su procedencia; hipótesis con su fila en el registro
- [ ] Nivel 3 SOLO confirmado con el usuario y con la decisión cerrada
```
