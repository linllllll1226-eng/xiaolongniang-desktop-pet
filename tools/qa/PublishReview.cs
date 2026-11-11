using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
public static class PublishReview {
 static readonly List<object> Cases=new List<object>();static MethodInfo Atomic;static string Root;
 static void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
 static object Publish(string path,string value){try{return Atomic.Invoke(null,new object[]{path,new{value=value}});}catch(TargetInvocationException error){throw error.InnerException;}}
 static void Case(string name,Action<string> body){string dir=Path.Combine(Root,"case-"+Cases.Count+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);try{body(dir);Cases.Add(new{name=name,ok=true});}catch(Exception error){Cases.Add(new{name=name,ok=false,error=error.Message,hresult=error.HResult,win32=error.HResult&65535});}}
 public static int Main(string[] args){string target=Path.GetFullPath(args[0]);Root=Path.GetFullPath(args[1]);Directory.CreateDirectory(Root);Atomic=Assembly.LoadFrom(target).GetType("WhiteDragonEvents.SessionEventRelay",true).GetMethod("Atomic",BindingFlags.Static|BindingFlags.NonPublic);
  Case("new_file_is_published",delegate(string dir){string path=Path.Combine(dir,"state.json");Publish(path,"new");Require(File.ReadAllText(path).Contains("new"),"New state was not published");});
  Case("existing_file_is_replaced",delegate(string dir){string path=Path.Combine(dir,"state.json");File.WriteAllText(path,"old");Publish(path,"new");Require(File.ReadAllText(path).Contains("new"),"Existing state was not replaced");});
  Case("shared_reader_defers_without_throwing",delegate(string dir){string path=Path.Combine(dir,"state.json");File.WriteAllText(path,"old");using(var reader=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){var watch=Stopwatch.StartNew();object result=Publish(path,"new");Require(result is bool&&!(bool)result,"Busy destination did not return deferred status");Require(watch.ElapsedMilliseconds<1000,"Busy publication blocked too long");}Require(File.ReadAllText(path)=="old","Deferred write changed the existing state");});
  Case("deferred_write_retries_after_release",delegate(string dir){string path=Path.Combine(dir,"state.json");File.WriteAllText(path,"old");using(var reader=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){Require(Publish(path,"during") is bool,"Busy write did not return a result");}Require((bool)Publish(path,"latest"),"Publication failed after the reader closed");Require(File.ReadAllText(path).Contains("latest"),"Latest state was not published after release");});
  Case("deferred_write_leaves_no_temporary_files",delegate(string dir){string path=Path.Combine(dir,"state.json");File.WriteAllText(path,"old");using(var reader=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){Publish(path,"new");}Require(Directory.GetFiles(dir,"*.tmp").Length==0,"Deferred write leaked a temporary file");});
  Case("nonsharing_io_error_is_not_hidden",delegate(string dir){bool raised=false;try{Publish(Path.Combine(dir,"missing","state.json"),"new");}catch(DirectoryNotFoundException){raised=true;}Require(raised,"A non-sharing I/O error was hidden");});
  bool ok=true;int passed=0;foreach(var item in Cases){bool value=(bool)item.GetType().GetProperty("ok").GetValue(item,null);ok&=value;if(value)passed++;}string hash;using(var sha=SHA256.Create())using(var input=File.OpenRead(target))hash=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();string json=new JavaScriptSerializer().Serialize(new{ok=ok,target_sha256=hash,passed=passed,total=Cases.Count,cases=Cases,scope="Exact private publisher method; synthetic local files and shared readers only"});File.WriteAllText(Path.Combine(Root,"publish-review.json"),json,new UTF8Encoding(false));Console.WriteLine(json);return ok?0:1;
 }
}
