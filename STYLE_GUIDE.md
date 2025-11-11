# Code Style Guide

## Core Principles

**DRY above all else** - Eliminate duplication ruthlessly

**Concise Functional Architecture:**
- Single-expression functions with self-documenting names
- Function composition over imperative blocks
- Comprehensions and chaining over loops
- Ternary and logical operators for control flow

**Aggressive Horizontal Compression:**
- Chain operations on single lines
- Inline unpacking and spreading
- Fluent method chaining
- Minimal vertical whitespace - functions flow together

**Functional Patterns:**
- Pure functions with clear input/output
- Method chaining and composition
- Immutable operations preferred
- No intermediate variables unless necessary

**Self-Documentation:**
- Function names eliminate need for comments
- Descriptive parameter names
- Action-oriented naming

## C# Specific Patterns

**LINQ Over Loops:**
```csharp
// Bad
var result = new List<string>();
foreach (var item in items)
{
    if (item.IsValid)
        result.Add(item.Name);
}

// Good
var result = items.Where(x => x.IsValid).Select(x => x.Name).ToList();
```

**Expression-Bodied Members:**
```csharp
// Bad
private bool IsValid(Item item)
{
    return item != null && item.Count > 0;
}

// Good
private bool IsValid(Item item) => item != null && item.Count > 0;
```

**Null Coalescing & Conditional:**
```csharp
// Bad
string value;
if (obj.Property != null)
    value = obj.Property;
else
    value = "default";

// Good
var value = obj.Property ?? "default";
```

**Pattern Matching:**
```csharp
// Bad
if (obj.TryGetProperty("name", out var name))
{
    return name.GetString();
}
else
{
    return null;
}

// Good
return obj.TryGetProperty("name", out var name) ? name.GetString() : null;
```

**Method Chaining:**
```csharp
// Bad
var json = await File.ReadAllTextAsync(path);
json = json.Trim('\0');
json = json.Trim('\uFEFF');

// Good
var json = (await File.ReadAllTextAsync(path)).Trim('\0', '\uFEFF');
```

**Inline Try-Catch for Simple Cases:**
```csharp
// When the only action is return/assign on error
private string? SafeParse(JsonElement elem) =>
    elem.TryGetProperty("value", out var val) ? val.GetString() : null;
```
