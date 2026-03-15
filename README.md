# Report API — ASP.NET Web API (.NET 8)

Reads from `etl.TRCP1_DataDictionary`, pivots the `DataKey`-encoded rows into a
clean VaR hierarchy table, then enriches each row with a **JSON-configurable,
function-based rule engine**.

---

## Source Table

```
etl.TRCP1_DataDictionary
  SystemDate  DATE
  Site        NVARCHAR      e.g. "New York"
  RevalType   NVARCHAR      e.g. "EOD"
  DataKey     NVARCHAR      e.g. "DPG_VAR_Net_HK Trading_HK"
  Value       DECIMAL       numeric value
  ValueTxt    NVARCHAR      short label  e.g. "HK"
  RunTime     DATETIME
```

### DataKey → Column mapping

| DataKey pattern | Maps to column | Example |
|---|---|---|
| `DPG_VAR_Net_<token>`  | **Net**      | `DPG_VAR_Net_HK Trading_HK` → Net = 362766.60 |
| `DPG_VAR_VaR*_<token>` | **VaRLimit** | `DPG_VAR_VaR*_Net` → VaRLimit of root node |

### Token → Hierarchy display name

| DataKey suffix token          | Hierarchy column         |
|-------------------------------|--------------------------|
| `Net`                         | VaR (root, depth 0)      |
| `HK Trading_HK`               | HK Trading (HK)          |
| `LN Trading_LN`               | LN Trading (LN)          |
| `NY Linear Trading_LATAM`     | Linear Trading (LATAM)   |
| `NY Linear Trading_NYRates`   | Linear Trading (NY Rates)|
| `NY Non-Linear Trading_NYOption` | Non-Linear Trading (NY Option) |

---

## Endpoints

| Method | Path | Description |
|---|---|---|
| `GET`  | `/api/v1/varreport?reportDate=2025-12-05&revalType=EOD` | Flat JSON rows |
| `POST` | `/api/v1/varreport` | Same via JSON body |
| `GET`  | `/api/v1/rules` | List loaded rules |
| `POST` | `/api/v1/rules/reload` | Hot-reload rules.json |
| `GET`  | `/health` | Health check |

### Sample response row

```json
{
  "hierarchy": "HK Trading (HK)",
  "net": 362766.6049,
  "vaRLimit": null,
  "depth": 2,
  "isSummary": false,
  "isLimitBreached": null,
  "hasNegativeNet": null,
  "severity": null,
  "ruleMessages": ["No VaR limit configured for this node"]
}
```

---

## Rule Engine Design

Rules live in **`rules.json`**.  
Each rule references two **registered C# functions** by name:

```
conditionFn  →  (VaRRow, RuleContext) → bool     evaluated first
actionFn     →  (VaRRow, params)      → void     runs only if condition is true
```

### rules.json schema

```json
{
  "name":        "LimitBreachRule",
  "description": "Human-readable description",
  "isActive":    true,
  "priority":    1,
  "conditionFn": "IsLimitBreached",
  "actionFn":    "SetLimitBreached",
  "actionParameters": {
    "severity": "HIGH",
    "message":  "VaR limit breached: Net exceeds VaRLimit"
  }
}
```

### Registered condition functions (`VaRConditionRegistry`)

| conditionFn | Returns true when… |
|---|---|
| `IsLimitBreached`   | Net > VaRLimit (both non-null) |
| `IsNetNegative`     | Net < 0 |
| `IsNetPositive`     | Net > 0 |
| `IsNetAbove5M`      | Net > 5,000,000 |
| `IsNetAbove1M`      | Net > 1,000,000 |
| `HasNoNet`          | Net is null |
| `HasNoVaRLimit`     | VaRLimit is null |
| `IsLeafNode`        | IsSummary = false |
| `IsSummaryNode`     | IsSummary = true |
| `IsMaxNetInReport`  | Net = max Net across all rows (uses RuleContext) |

### Registered action functions (`VaRActionRegistry`)

| actionFn | What it does |
|---|---|
| `SetLimitBreached`  | Sets `isLimitBreached = true`, escalates severity, adds message |
| `SetNegativeNet`    | Sets `hasNegativeNet = true`, escalates severity, adds message |
| `EscalateSeverity`  | Upgrades severity if the new level is higher (never downgrades) |
| `AddInfo`           | Appends a message only — no severity change |
| `MarkSummary`       | Sets `isSummary = true`, adds message |

### Adding a new rule (zero code changes)

Edit `rules.json`, add an entry, then call `POST /api/v1/rules/reload`.

### Adding a new condition or action (one place)

Register a new lambda in `VaRConditionRegistry._conditions`  
or a new method in `VaRActionRegistry._actions`. Nothing else needs changing.

---

## Quick Start

```bash
# 1. Set connection string in appsettings.json
# 2. Run
dotnet restore && dotnet run

# Swagger UI
https://localhost:5001/swagger
```
