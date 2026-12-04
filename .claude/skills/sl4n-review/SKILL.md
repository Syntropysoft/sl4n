---
name: sl4n-review
description: Revisión de un cambio ya implementado en sl4n, hecha por un agente independiente que no ve la conversación de quien implementó. Dispara con "/sl4n-review <ficha|rama>", "revisá la ficha", "revisá el fix", "falta la revisión de". Contrasta el código con los criterios, sondea los modos de falla, corre el gate completo, clasifica Bug o Sugerencia. No corrige el código.
argument-hint: "[ficha | PEDIDO-*.md | rama]"
context: fork
agent: general-purpose
---

# /sl4n-review — revisión por un agente independiente

Corre en un agente aparte (`context: fork`): arranca sin la conversación de quien implementó, así que
lo que concluye sale del código, no de lo que esa sesión cree haber hecho. A revisar: `$ARGUMENTS`.
Viene del kit v18 (`/stk-review` de stockflow, 2026-12): la sesión que implementa ya cree que anda.

## Cuándo usar / Cuándo NO
- ✅ Un cambio implementado antes de su PR a `develop`. **Obligatoria** en lo que toca el worker, el
  canal o el masking, y en todo pedido de un consumidor (`PEDIDO-*.md`); en lo demás, cuando se pide.
- ❌ NO para algo sin implementar ni para un análisis: no hay código que contrastar.
- ❌ NO corrige: quien revisa no toca `src/` ni `tests/`. Lo que hay que cambiar queda escrito para
  quien implementa.

## Pre-flight (checklist bloqueante)
- [ ] **Normalizar `$ARGUMENTS`:** un ítem de `PARITY-ROADMAP.md` (por su título), un `PEDIDO-*.md`
  o una rama. Una coincidencia → declarar cuál se tomó; cero o varias → decirlo y frenar.
- [ ] **Firma:** el nombre y el id **exactos** del modelo, tomados del prompt de sistema de este
  agente. Van en la primera línea de lo que se devuelve.
- [ ] **Qué se revisa:** el rango `develop..<rama>` más lo que haya sin commitear en los archivos de
  la ficha (`git status`, `git diff`). Declarar el rango. Lo que no es de esta ficha no se revisa.
- [ ] Leer, en este orden: los criterios de la ficha, `.claude/proof-of-bug.md` completo, y el chasis
  §0 y §4. **Lo que el CHANGELOG o el commit dicen que se hizo se lee después del código.**

## Workflow
1. **Leer el código del rango entero**, no solo el diff: cada archivo tocado y quién lo llama, y en
   qué hilo corre (el que loguea o el worker).
2. **Criterio por criterio:** el test o la línea que lo cumple. Un criterio sin un test que pueda
   dar rojo no está cumplido: está afirmado.
3. **Contra las invariantes del chasis §4,** par por par. Primero lo que ningún gate mira (§5.1):
   el bump (la validación de paquete solo ve lo que rompe), lo emitido, `llms.txt`, README.
4. **Modos de falla** (chasis §3.2): por cada camino feliz, enumerar los suyos y marcar cuáles tienen
   test. Los que no, **sondearlos** con un programa o test de prueba en el scratchpad, fuera del
   repo, y anotar qué dio (`empírico`); lo no probado es `hipótesis`, y se dice.
5. **Los tests:** ¿cada uno puede dar rojo? Si hace falta, romper el código a propósito en una copia
   y ver que alguno falla. Buscar el que usa `Channel.CreateUnbounded` donde el cambio depende del
   canal acotado de producción.
6. **El gate, corrido por este agente:** el del chasis §5 completo, smoke AOT incluido. No vale el
   verde que declara quien implementó.
7. **Recién ahora** leer lo que dicen el CHANGELOG, el commit y la ficha: cada afirmación (conteos,
   mediciones del benchmark) se comprueba o se marca «sin comprobar».
8. **Clasificar cada hallazgo** con `.claude/proof-of-bug.md` §1 — Bug (con su camino de falla) o
   Sugerencia — y darle destino: Bug de este cambio → «Para corregir»; Bug de otra cosa → ítem nuevo
   en `PARITY-ROADMAP.md`; Sugerencia que vale la pena → un ítem de sugerencias; el resto,
   descartado con una línea de por qué.
9. **Dejar la revisión escrita:** en un `PEDIDO-*.md`, una sección «## Revisión (modelo, fecha)» al
   final, de hasta 40 líneas; en un ítem del roadmap, una línea con el veredicto debajo del ítem.
   El detalle va en lo que se devuelve.
10. **Devolver** el veredicto (Aprobada / Con cambios), los hallazgos en una línea cada uno y los
    gates que corrieron. No commitear.

## Invariantes del repo (❌ NEVER / ✅ ALWAYS)
- Las del §0 y §4 de `.claude/rules/00-chasis.md`, sin re-explicarlas acá.
- ❌ NEVER aprobar por lo que dice un commit o el CHANGELOG. ✅ ALWAYS por lo que este agente leyó,
  corrió o sondeó.
- ❌ NEVER corregir el código revisado. ✅ ALWAYS el hallazgo con su forma y su test, para quien
  implementa — un arreglo del revisor queda sin revisar.
- ❌ NEVER «no encontré nada» sin decir qué se miró. ✅ ALWAYS la lista de lo sondeado.

## Gate de salida (obligatorio)
Copiar el gate del chasis §5 y sumarle:
```
- [ ] cada criterio, con su test o su línea; los que no, listados
- [ ] cada hallazgo con su camino de falla y su destino
- [ ] lo sondeado fuera de los tests, con su procedencia (`empírico` o `hipótesis`)
- [ ] revisión escrita y firmada con el nombre y el id exactos del modelo
- [ ] nada cambiado en src/ ni tests/; nada commiteado
```
Un gate que no pudo correr se dice explícito: no se finge verde.
