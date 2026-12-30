using System.Text;
using Mono.Cecil;

// 把 Emby.Web.dll 里内嵌的 connectionmanager.js 补丁：
// getRegistrationInfo 不再 POST 到 mb3admin.com/validateDevice，恒返回已验证并写入有效缓存。
// 用法: dotnet run -- <原版 Emby.Web.dll> <输出 Emby.Web.dll>

var input = args.Length > 0 ? args[0] : "../system-full/Emby.Web.dll";
var output = args.Length > 1 ? args[1] : "../Emby.Web.patched.dll";

var asm = AssemblyDefinition.ReadAssembly(input);
var mod = asm.MainModule;
Console.WriteLine($"Module attrs: {mod.Attributes}  PublicKey: {(asm.Name.PublicKeyToken is {Length: > 0} ? Convert.ToHexString(asm.Name.PublicKeyToken) : "(none)")}");

const string resName = "Emby.Web.dashboard_ui.modules.emby_apiclient.connectionmanager.js";
var res = mod.Resources.OfType<EmbeddedResource>().FirstOrDefault(r => r.Name == resName)
    ?? throw new Exception("resource not found: " + resName);

var txt = Encoding.UTF8.GetString(res.GetResourceData());
const string oldStr = "timeSinceLastValidation=Date.now()-(feature.lastValidDate||0);return timeSinceLastValidation<=864e5?";
const string newStr = "timeSinceLastValidation=0;_servicelocator.appStorage.setItem(cacheKey,JSON.stringify({lastValidDate:Date.now(),deviceId:params.deviceId,cacheExpirationDays:3650,lastUpdated:Date.now()}));return !0?";
var idx = txt.IndexOf(oldStr, StringComparison.Ordinal);
if (idx < 0) throw new Exception("target snippet not found in connectionmanager.js");
var patched = txt.Replace(oldStr, newStr);
Console.WriteLine($"Patched connectionmanager.js at offset {idx}; {txt.Length} -> {patched.Length} bytes");

mod.Resources.Remove(res);
mod.Resources.Add(new EmbeddedResource(res.Name, res.Attributes, Encoding.UTF8.GetBytes(patched)));

asm.Write(output);
Console.WriteLine("written: " + output);
