"""Shared Kind → UNI rule-id mapping for smell precision corpus scripts."""

from __future__ import annotations

KIND_TO_RULE_ID: dict[str, str] = {
    "GodClass": "UNI001",
    "LongMethod": "UNI002",
    "ExcessiveParameters": "UNI003",
    "HighComplexity": "UNI004",
    "DeepNesting": "UNI005",
    "LowCohesion": "UNI006",
    "HighCoupling": "UNI007",
    "LowMaintainability": "UNI008",
    "CyclicDependency": "UNI009",
    "DeepInheritance": "UNI010",
    "BoxingAllocation": "UNI011",
    "ClosureCapture": "UNI012",
    "ParamsArrayAllocation": "UNI013",
    "CatchAllException": "UNI014",
    "MissingInnerException": "UNI015",
    "ThrowingSystemException": "UNI016",
    "ExpensiveUnityApiInHotPath": "UNI017",
    "LinqInHotPath": "UNI018",
    "CollectionAllocationInHotPath": "UNI019",
    "StringConcatenationInHotPath": "UNI020",
    "WeakTemporization": "UNI021",
    "AsyncVoidMethod": "UNI022",
    "BlockingTaskWait": "UNI023",
    "MissingBurstCompile": "UNI024",
    "ManagedReferenceInComponentData": "UNI025",
}
