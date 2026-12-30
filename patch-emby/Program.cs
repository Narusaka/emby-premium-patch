using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// 把 Emby.Server.Implementations.dll 里 PluginSecurityManager 的 4 个 Premium 判定方法改成恒真。
// 用法: dotnet run -- <原版dll> <输出dll>

var input = args.Length > 0 ? args[0] : "../emby-dlls/Emby.Server.Implementations.dll";
var output = args.Length > 1 ? args[1] : "../Emby.Server.Implementations.patched.dll";

// Cecil 写泛型方法实例化时要解析引用程序集，给它一个搜索目录
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(input))!);
var asm = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { AssemblyResolver = resolver });
var mod = asm.MainModule;
var ts = mod.TypeSystem;

var mgr = (TypeDefinition)mod.GetType("Emby.Server.Implementations.Security.PluginSecurityManager", true);

// ---------- 复用模块里已有的 TypeReference，避免新增 AssemblyRef ----------
TypeReference TypeRef(string full) => mod.GetTypeReferences().First(t => t.FullName == full);
var taskRef       = TypeRef("System.Threading.Tasks.Task");        // 非泛型 Task
var taskGeneric   = TypeRef("System.Threading.Tasks.Task`1");      // Task<T>
var dateTimeOffsetRef = TypeRef("System.DateTimeOffset");

// Task<TResult> FromResult<TResult>(TResult result) —— 静态泛型方法，手写引用
var fromResult = new MethodReference("FromResult", taskGeneric, taskRef) { HasThis = false };
var T = new GenericParameter("TResult", fromResult);
fromResult.GenericParameters.Add(T);
fromResult.ReturnType = new GenericInstanceType(taskGeneric) { GenericArguments = { T } };
fromResult.Parameters.Add(new ParameterDefinition(T));

MethodReference FromResultBool()
{
    var g = new GenericInstanceMethod(fromResult);
    g.GenericArguments.Add(ts.Boolean);
    return g;
}
MethodReference FromResultRec(TypeReference recRef)
{
    var g = new GenericInstanceMethod(fromResult);
    g.GenericArguments.Add(recRef);
    return g;
}

// ---------- 把方法体替换为 return Task.FromResult(true); ----------
void PatchBool(MethodDefinition m)
{
    Console.WriteLine($"Patching bool: {m.Name}({string.Join(", ", m.Parameters.Select(p => p.ParameterType.Name))})");
    m.Body = new MethodBody(m);
    // 去掉 async 状态机特性，避免指向已无用的嵌套类型
    foreach (var ca in m.CustomAttributes.Where(c => c.AttributeType.Name.Contains("AsyncStateMachine")).ToList())
        m.CustomAttributes.Remove(ca);
    var il = m.Body.GetILProcessor();
    il.Emit(OpCodes.Ldc_I4_1);
    il.Emit(OpCodes.Call, FromResultBool());
    il.Emit(OpCodes.Ret);
}

// ---------- GetRegistrationStatus: return Task.FromResult(new MBRegistrationRecord{ IsRegistered=true, IsValid=true, IsTrial=false, ExpirationDate=MaxValue }); ----------
void PatchRecord(MethodDefinition m)
{
    Console.WriteLine($"Patching record: {m.Name}(...)");
    m.Body = new MethodBody(m);
    foreach (var ca in m.CustomAttributes.Where(c => c.AttributeType.Name.Contains("AsyncStateMachine")).ToList())
        m.CustomAttributes.Remove(ca);

    // MBRegistrationRecord 的 TypeReference 从返回类型 Task<MBRegistrationRecord> 的泛型参数拿
    var recRef = ((GenericInstanceType)m.ReturnType).GenericArguments[0];
    var recCtor = new MethodReference(".ctor", ts.Void, recRef) { HasThis = true };
    var setReg = new MethodReference("set_IsRegistered", ts.Void, recRef) { HasThis = true };
    setReg.Parameters.Add(new ParameterDefinition(ts.Boolean));
    var setValid = new MethodReference("set_IsValid", ts.Void, recRef) { HasThis = true };
    setValid.Parameters.Add(new ParameterDefinition(ts.Boolean));
    var setTrial = new MethodReference("set_IsTrial", ts.Void, recRef) { HasThis = true };
    setTrial.Parameters.Add(new ParameterDefinition(ts.Boolean));
    var setExp = new MethodReference("set_ExpirationDate", ts.Void, recRef) { HasThis = true };
    setExp.Parameters.Add(new ParameterDefinition(dateTimeOffsetRef));
    var maxVal = new FieldReference("MaxValue", dateTimeOffsetRef, dateTimeOffsetRef);

    var il = m.Body.GetILProcessor();
    il.Emit(OpCodes.Newobj, recCtor);
    il.Emit(OpCodes.Dup); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Callvirt, setReg);
    il.Emit(OpCodes.Dup); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Callvirt, setValid);
    il.Emit(OpCodes.Dup); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Callvirt, setTrial);
    il.Emit(OpCodes.Dup); il.Emit(OpCodes.Ldsfld, maxVal); il.Emit(OpCodes.Callvirt, setExp);
    il.Emit(OpCodes.Call, FromResultRec(recRef));
    il.Emit(OpCodes.Ret);
}

foreach (var m in mgr.Methods)
{
    if (m.Name == "IsSupporter" && m.Parameters.Count == 1) PatchBool(m);
    else if (m.Name == "IsFeatureAllowed" && m.Parameters.Count >= 2 && m.Parameters.Count <= 3) PatchBool(m);
    else if (m.Name == "GetRegistrationStatus" && m.Parameters.Count == 2) PatchRecord(m);
}

asm.Write(output);
Console.WriteLine($"written: {output}");
