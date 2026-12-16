# VS Procedure Helper – Arkitektur & Utvecklingsplan

En Visual Studio-extension (VSIX) för **T-SQL (SQL Server)** som förenklar navigering och statisk analys av lagrade procedurer genom att kombinera källkodsfiler i projektet (`.sql`) med metadata direkt från SQL Server.

---

## 1. Huvudfunktioner

### A. Snabbnavigering (Ctrl + Klick)
* **Måluppslag:** Identifierar proceduranrop (`EXEC` / `EXECUTE`) under markören och normaliserar namn (t.ex. `MinProc` $\rightarrow$ `dbo.MinProc`).
* **Hybriduppslag:**
  1. Söker först i lösningens `.sql`-filer (SSDT / database projects).
  2. Om definitionen saknas lokalt, hämtas den via SQL Server (`sys.sql_modules`) och öppnas i en skrivskyddad/temporär editorflik.
* **Visuell feedback:** Tydlig editor-markering av statiska proceduranrop. I den första out-of-process-prototypen är markeringen alltid synlig; Ctrl-styrd hovring och Quick Info är inte implementerade.

### B. Hierarki- och Beroendeträd (Högerklick $\rightarrow$ "Visa procedurhierarki")
Öppnar ett dockningsbart **ToolWindow** med interaktiv trädvy:
* **Uppströms (Callers):** Vilka procedurer som anropar den valda proceduren.
* **Nedströms (Callees):** Hela anropskedjan nedåt samt berörda tabeller.
* **Interaktion:** Dubbelklick på en nod navigerar direkt till proceduren/raden. Filtrering på risknivå och sökning i trädet.

### C. Automatiska riskmarkeringar i trädet
Varje nod och kant i trädet analyseras och märks upp med ikoner, färger och förklarande tooltips:
1. **Rekursiva anrop:** Direkt rekursion ($A \rightarrow A$) och indirekt rekursion ($A \rightarrow B \rightarrow A$).
2. **Cirkulära beroenden:** Detektering av starkt sammanhängande komponenter (t.ex. via Tarjans algoritm) i både anrops- och objektberoendegrafen.
3. **Transaktionsgränser:**
   * Spårning av `BEGIN TRAN`, `COMMIT`, `ROLLBACK` och `@@TRANCOUNT` över procedurgränser.
   * Varning när en underprocedur gör `ROLLBACK` utan att ta hänsyn till yttre transaktioner, eller där `BEGIN TRAN` saknar garanterad stängning i `TRY...CATCH`.
4. **Potentiella låsningsrisker:**
   * Skrivoperationer (`INSERT`, `UPDATE`, `DELETE`, `MERGE`) i öppna transaktioner som följs av tunga `SELECT` eller nästlade proceduranrop.
   * Läs-sedan-uppdatera-mönster i transaktion utan `UPDLOCK`/`HOLDLOCK`.
   * Olika tabellåtkomstordning mellan grenar (deadlock-indikator).
   * Användning av `NOLOCK` / `READ UNCOMMITTED` på tabeller som samtidigt modifieras i flödet.

### D. Tabellöversikt
En separat flik/panel i samma ToolWindow som sammanställer alla tabeller som berörs i det aktuella procedurträdet:
* **Kolumner:** Tabellnamn (`schema.tabell`), Operationer (`SELECT`, `INSERT`, `UPDATE`, `DELETE`, `MERGE`, `TRUNCATE`), Anropande procedurer, Transaktionskontext samt Riskflaggor.
* **Filtrering:** Snabbfilter för skrivoperationer (CRUD-matris) och tabeller med låsningsvarningar.

---

## 2. Rekommenderad lösningsstruktur

Separera affärslogik och SQL-analys från Visual Studio-specifik kod för enklare testning och utveckling:

```text
VSProcedureHelper.slnx
├── src/
│   ├── VSProcedureHelper.Core/          # Ren C# (.NET 10)
│   │   ├── Models/                      # ProcedureNode, TableAccess, CallEdge, RiskWarning
│   │   ├── Parsing/                     # ScriptDom (TSql160Parser) AST-analys
│   │   ├── Graph/                       # Grafbygge, cykeldetektering (Tarjan), rekursion
│   │   ├── Rules/                       # Regler för transaktioner & låsningsrisker
│   │   └── Providers/                   # Abstraktion för filsystem + SQL Server-metadata
│   └── VSProcedureHelper.Extension/     # VSIX, .NET 10 out-of-process Extensibility SDK
│       ├── Commands/                    # Högerklicksmeny (.vsct) & ToolWindow-kommandon
│       ├── Navigation/                  # TextView taggers och procedurnavigering
│       ├── ToolWindows/                 # Remote UI (Trädvy + Tabellöversikt)
│       └── Services/                    # Anslutningshantering & cache per lösning
│
└── tests/
    └── VSProcedureHelper.Core.Tests/    # MSTest, net10.0
```

---

## 3. Tekniska nyckelkomponenter

| Komponent | Rekommenderat paket / API | Syfte |
| :--- | :--- | :--- |
| **SQL-parser** | `Microsoft.SqlServer.TransactSql.ScriptDom` | Officiell T-SQL AST-parser. Ger exakt träff på `ExecuteStatement`, `BeginTransactionStatement`, tabellreferenser och table hints (`WITH (NOLOCK)`). |
| **Databasmetadata** | `Microsoft.Data.SqlClient` | Hämtar `sys.sql_modules`, `sys.procedures`, `sys.tables` och `sys.sql_expression_dependencies` som komplement till `.sql`-filer. |
| **VS Integration** | `Microsoft.VisualStudio.Extensibility.Sdk` + `Microsoft.VisualStudio.Extensibility.Build` | Out-of-process editor-taggers, kommandon och Remote UI på .NET 10. |
| **Grafanalys** | Egen riktad graf + Tarjans algoritm | Snabb traversering uppströms/nedströms samt detektering av cykler och rekursion. |

---

## 4. Hybridstrategi: Filer + Databas

För att hantera scenariot där delar av koden ligger lokalt och delar enbart finns i databasen används en prioriterad resolver:

1. **Indexera arbetsytan:** Skanna `.sql`-filer i öppen lösning vid laddning och uppdatera inkrementellt när filer sparas med Visual Studio Extensibility SDK:ns editorhändelser.
2. **Komplettera från SQL Server:** Vid vald databasanslutning laddas metadata för procedurer och tabeller in i en lokal minnescache.
3. **Konflikthantering:** Om en procedur finns både lokalt och i databasen används den lokala versionen (med valfri indikator om den skiljer sig från databasen).

---

## 5. Stegvis utvecklingsplan

- [ ] **Steg 1 – Core & AST-parser:** Sätt upp `VSProcedureHelper.Core` med `ScriptDom` och bygg en parser som extraherar `EXEC`-anrop, tabelloperationer och transaktionsnyckelord ur T-SQL-strängar.
- [ ] **Steg 2 – Graf & Regelmotor:** Implementera beroendegrafen samt analysregler för rekursion, cirkulära beroenden, transaktionsgränser och låsningsrisker. Täck med enhetstester.
- [ ] **Steg 3 – Hybrid-provider:** Bygg inläsning från både `.sql`-filer och SQL Server (`sys.sql_modules`).
- [ ] **Steg 4 – VSIX-skal & ToolWindow:** Skapa out-of-process VSIX-projektet på .NET 10 med Remote UI för hierarkiträdet och tabellöversikten.
- [ ] **Steg 5 – Ctrl+klick & Högerklick:** Koppla editor-händelser för Ctrl+klick-navigering samt snabbmenykommando för att öppna/fokusera trädet på vald procedur.