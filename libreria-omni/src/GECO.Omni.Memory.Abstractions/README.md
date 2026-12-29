# GECO.Omni.Memory.Abstractions

Public stable contracts for the GECO.Omni Memory subsystem.

## API Stability Declaration

This package follows **strict SemVer**:

| Change type | Version bump |
|---|---|
| New interface method | **Major** |
| New optional record property | Minor |
| New record type or interface | Minor |
| Rename / remove anything public | **Major** |
| Behaviour change in a model (validation rules, defaults) | **Major** |

### V1.x stability guarantee

All types in this package are considered **public API** as of V1.0.
No `internal` types are exposed. Breaking changes require a major version bump and a deprecation period of at least one release cycle.

### Deprecation policy

1. The member is marked `[Obsolete("Message. Use X instead.", error: false)]` in a minor release.
2. It is removed only in the next major release.
3. Migration notes are published in the framework changelog (not included in this copy).

### Breaking change criteria

A change is breaking if it:
- Removes or renames a public type, method, property, or record parameter.
- Changes a method signature (parameter types, return type, added non-optional parameter).
- Changes record primary constructor parameters (positional records are structural contracts).
- Changes the semantics of a validation rule (e.g. `MemoryCategory` format regex).

## Zero-dependency policy

This project has **no NuGet dependencies**. Only the BCL and `System.Text.Json` (included in `net10.0`) are used.
Any PR that adds a `<PackageReference>` to this project will be rejected.

## Package layout

```
GECO.Omni.Memory.Abstractions
├── Models/               immutable data records
│   ├── MemoryContent.cs      abstract base + TextMemoryContent
│   ├── MemoryScope.cs        abstract base + Tenant/Project/User/Composite
│   ├── MemoryCategory.cs     validated hierarchical tag + BuiltIn statics
│   ├── MemoryItem.cs         primary stored record
│   ├── MemoryItemDraft.cs    write input (framework fills managed fields)
│   ├── EmbeddingMetadata.cs
│   ├── MemoryQuery.cs
│   ├── MemoryScopeFilter.cs
│   ├── MemoryCategoryFilter.cs
│   ├── RecallScoringConfig.cs
│   ├── MemoryRecallResult.cs
│   ├── MemoryRecallScore.cs
│   ├── MemoryConversationMessage.cs
│   ├── ConsolidationContext.cs
│   ├── ConsolidationResult.cs
│   ├── MemoryAuditEntry.cs
│   ├── MemoryHealthStatus.cs
│   ├── TenantMemoryStats.cs
│   ├── MemoryCost.cs
│   ├── QuotaCheckResult.cs
│   └── MemoryOperationException.cs  (+ MemoryNotFoundException, MemoryQuotaExceededException, MemoryEmbeddingException)
├── IMemoryStore.cs          CRUD + vector search (backend port)
├── IMemoryService.cs        high-level consumer facade
├── IEmbeddingProvider.cs    single-provider embedding port
├── IEmbeddingRouter.cs      content-type routing
├── IMemoryConsolidator.cs   distillation pipeline
├── IMemoryAuditLog.cs       append-only audit log
├── IMemoryDiagnostics.cs    health + stats + explain + replay
├── IRecallScorer.cs         scoring strategy
└── IMemoryQuotaPolicy.cs    cost tracking + soft quota
```

## Namespace

All types live in `namespace GECO.Omni.Memory`.
