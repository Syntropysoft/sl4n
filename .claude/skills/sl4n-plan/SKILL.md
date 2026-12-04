---
name: sl4n-plan
description: Planificar un cambio en sl4n — ítem del roadmap o pedido de un consumidor → plan con resultado observable, bump semver, fail-paths con su test nombrado y pasos que dejan el gate en verde. Dispara con "/sl4n-plan", "planificá", "cómo encaro", "armá el plan para", "armá el prompt para". No escribe código.
argument-hint: "[ítem del roadmap | archivo PEDIDO-*.md | tarea]"
---

# /sl4n-plan — pedido → plan ejecutable

Convierte un pedido en un plan con el riesgo ya identificado. **No escribe código de producción.**
Su salida la consume `/sl4n-dev`.

## Cuándo usar / Cuándo NO
- ✅ Feature, fix o refactor que toca más de un archivo, o cualquier cambio que roce la superficie
  pública, el pipeline del worker o el canal.
- ✅ Un pedido de un consumidor (`PEDIDO-*.md` en la raíz): sus criterios son el contrato del plan.
  Los que están en `pedidos/` ya se cumplieron: sirven de antecedente, no de ficha.
- ❌ NO para un cambio de una línea evidente → directo a `/sl4n-dev`.
- ❌ NO ejecuta nada: no abre rama, no corre tests, no toca el roadmap.

## Pre-flight (checklist bloqueante)
- [ ] **Normalizar `$ARGUMENTS` ANTES de rechazarlo** (`.claude/authoring-skills.md` §4.2): una
  ficha de sl4n es un ítem `- [ ]` de `PARITY-ROADMAP.md`, identificado por su título en negrita,
  o un archivo `PEDIDO-*.md`. Buscar el término en los dos. Una coincidencia → declarar cuál se
  tomó; cero o varias → pedir cuál. ❌ NEVER elegir por criterio propio ante ambigüedad real.
- [ ] Si el ítem está marcado `[x]`, decirlo y frenar: está cerrado.
- [ ] **Clasificar el TIPO:** ¿implementa código, o es un análisis/spike que no implementa? El tipo
  decide el template: `.claude/templates/task-prompt.md` o `.claude/templates/task-prompt-spike.md`.
- [ ] **¿Espera a un tercero?** (otra versión de MEL, una respuesta del consumidor, un release de
  la referencia Node) → decirlo antes del plan, con el estado real o "no verificado", y qué parte
  SÍ se puede trabajar igual.

## Workflow
1. **Resultado observable** en una frase ("después de esto, X hace Y"). Si no sale, falta
   información: preguntarla. Si la conversación todavía está redefiniendo el objetivo, decirlo y
   frenar — no se planifica contra un blanco móvil.
2. **Clasificar el cambio**, porque cada uno tiene un plan distinto:
   - `interno` — no cambia superficie ni salida emitida. Patch.
   - `aditivo` — tipo, miembro o campo emitido nuevo, compatible. Minor.
   - `breaking` — cambia o quita algo público, incluido el constructor o el `Deconstruct` de un
     `record` posicional. Major + nota de migración.
   - `fix` — corrige comportamiento. Patch, salvo que el fix mismo sea breaking.
   El bump sale de la superficie pública y de lo que se emite, no del tamaño del diff. El gate
   (validación de paquete, chasis §5.1) solo atrapa lo que rompe contra la última versión
   publicada; aditivo vs. interno, y lo emitido, se deciden leyendo los tipos públicos tocados.
3. **Fronteras abiertas** (chasis §0): listar cada decisión que es un principio y no una técnica
   — qué se cuenta y dónde, qué promete el contrato, qué se descarta. Esas se le preguntan al
   usuario ANTES de entregar el plan como cerrado.
4. **Archivos**, agrupados: `src/<paquete>/` · `tests/sl4n.Tests/` · `tests/sl4n.AotSmoke/` ·
   `benchmarks/` · `llms.txt` · `README.md` · `CHANGELOG.md` · `PARITY-ROADMAP.md`.
5. **Fail-paths** que introduce el cambio, cada uno con su test nombrado (chasis §3.2). Un plan sin
   fail-paths está incompleto. Si es un bug: el test en rojo va primero (`.claude/proof-of-bug.md` §2).
6. **Pasos ordenados** para que el gate quede verde en cada corte: el `pre-commit` corre build y
   tests, así que un corte rojo ni siquiera commitea.
7. **Riesgos**, cada uno con cómo se detectaría.
8. Si se pidió el prompt de sesión: leer el template del TIPO tal cual está versionado y rellenarlo
   con datos reales; lo que falte se marca `SIN DECLARAR`.

## Formato de salida
```
## Resultado observable
## Clasificación          interno | aditivo | breaking | fix  → patch | minor | major
## Fronteras abiertas     (preguntas al usuario, o "ninguna")
## Pasos                  1. <paso> — archivos — gate verde al terminar: sí/no
## Fail-paths             | Entrada adversarial | Esperado | Test a escribir |
## Superficie pública     sin cambios | tipos/miembros que entran, cambian o salen
## Paridad con Node       no aplica | qué ítem de PARITY-ROADMAP.md cambia
## Docs                   llms.txt · README · CHANGELOG [Unreleased] — cuáles y por qué
## Riesgos                - <riesgo> → detectado por <test / gate / benchmark>
```

## Gate de salida (obligatorio)
```
- [ ] ficha normalizada: se declaró cuál se tomó
- [ ] resultado observable en una frase
- [ ] clasificación + bump justificados por el contrato
- [ ] fronteras abiertas listadas y preguntadas (o "ninguna")
- [ ] fail-paths con su test nombrado; si es bug, el rojo primero
- [ ] cada paso deja el gate en verde
- [ ] nada ejecutado ni escrito en el repo
```
