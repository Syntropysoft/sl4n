---
name: sl4n-dev
description: Implementar un cambio en sl4n hasta el gate en verde — test primero, "logging never throws", Native AOT ejecutado, paridad registrada. Dispara con "/sl4n-dev", "implementá", "codeá el plan", "hacé el fix de", "agregá el transport/método/opción". Obliga a leer la ficha y la zona afectada antes de tocar código, y a reescribir los tests que queden mintiendo.
argument-hint: "[ficha | plan | tarea]"
---

# /sl4n-dev — implementar con pre-flight y gate real

## Cuándo usar / Cuándo NO
- ✅ Implementar una ficha, un fix o un refactor con alcance escrito (un plan de `/sl4n-plan`, un
  ítem de `PARITY-ROADMAP.md`, un `PEDIDO-*.md`).
- ❌ NO arranca sin alcance escrito: "hacé que ande" no es un alcance.
- ❌ NO para spikes o análisis que declaran que no implementan.
- ❌ NO decide fronteras (chasis §0): si en el medio aparece una, se frena y se pregunta.

## Pre-flight (checklist bloqueante)
- [ ] Leer la ficha completa: criterios, archivos, fail-paths del plan.
- [ ] Ubicar la zona en el código real, leyéndolo: `Sl4nLogger` (hilo que loguea) → `Sl4nChannel`
  (acotado, `DropOldest`) → `Sl4nTransportWorker` (un solo lector: `Build` y `Deliver`) →
  `ITransport`. Lo que corre en cada hilo decide dónde va el cambio.
- [ ] Si es un BUG: el test en rojo va PRIMERO, por la causa real (`.claude/proof-of-bug.md` §2).
- [ ] `git status` y rama: se trabaja en `develop` o en una rama desde `develop`; nunca en `main`.

## Workflow
1. **Test en rojo** (bug) o el spec del comportamiento nuevo — nunca después del "ya funciona".
   Los arneses del worker en los tests usan `Channel.CreateUnbounded`: si el cambio toca el tope
   del canal, el test arma el canal de producción (`Sl4nChannel.Create`), o no prueba nada.
2. **Implementación mínima** que respeta el chasis §4. Ante conflicto entre la ficha y una
   invariante, se frena y se reporta; no se improvisa una excepción.
3. **Fail-paths** (chasis §3.2): cada fallo sale por contador de `Sl4nStats` y `OnLogFailure`,
   nunca como excepción al caller ni como un worker muerto.
4. **Contrato:** si cambió algo público, los doc-comments XML (el build los exige), `llms.txt` si
   un agente consumidor necesita saberlo, y el README si cambia un número o una promesa que cita.
5. **Gate completo** (chasis §5), smoke AOT incluido. Si el cambio toca el costo por línea, el
   benchmark del repo (`benchmarks/sl4n.Benchmarks`) contra la línea base del README, en Release.
6. **Tests viejos:** ninguno puede quedar en verde mintiendo sobre el comportamiento nuevo.
7. **Estado:** `CHANGELOG.md` bajo `## [Unreleased]`, el ítem de `PARITY-ROADMAP.md` marcado con lo
   que se hizo **en vez** de lo propuesto si difirió. Un `PEDIDO-*.md` cumplido se mueve de la raíz a
   `pedidos/`, con sus criterios tildados, un bloque «Estado: hecho en la X.Y.Z» arriba y, en cada
   criterio resuelto distinto, el porqué; lo que no se hizo queda como ítem del roadmap.
8. Commit con test + fix juntos, en verde. Cierre: `/sl4n-learn`.

## Invariantes del repo (❌ NEVER / ✅ ALWAYS)
- Las del §0 y §4 de la capa siempre-cargada (`.claude/rules/00-chasis.md`), sin re-explicarlas acá.
- ❌ NEVER declarar "listo" sin que el gate haya corrido. ✅ ALWAYS el gate es la prueba.

## Gate de salida (obligatorio)
Copiar el gate del chasis §5 y sumarle lo específico de la tarea:
```
- [ ] el test en rojo se vio rojo antes del fix (bug), con la causa real
- [ ] cada fail-path del plan, con su test
- [ ] superficie pública: lo que cambió, con su bump decidido
- [ ] benchmark corrido si el cambio toca el costo por línea (o "no aplica", con el porqué)
```
