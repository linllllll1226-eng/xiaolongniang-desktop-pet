using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

public static class TailRecoveryReview {
 static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
 static readonly UTF8Encoding Utf8=new UTF8Encoding(false);
 static readonly List<object> Cases=new List<object>();
 static Type TailType,ChatsType;
 static string Root;
 static string Hash(string path){using(var sha=SHA256.Create())using(var file=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();}
 static void Require(bool condition,string why){if(!condition)throw new InvalidOperationException(why);}
 sealed class Tail:IDisposable {
  readonly object instance;
  public Tail(string path,bool end,long history){instance=Activator.CreateInstance(TailType,new object[]{path,end,history});}
  public List<string> Poll(){return new List<string>((IEnumerable<string>)TailType.GetMethod("Poll").Invoke(instance,null));}
  public bool AtEnd{get{return (bool)TailType.GetProperty("AtEnd").GetValue(instance,null);}}
  public int Oversized{get{return (int)TailType.GetField("OversizedLines").GetValue(instance);}}
  public void Dispose(){((IDisposable)instance).Dispose();}
 }
 static void Case(string name,Action<string> action){
  string folder=Path.Combine(Root,"case-"+Cases.Count.ToString("00"));Directory.CreateDirectory(folder);
  try{action(folder);Cases.Add(new{name=name,ok=true});}
  catch(Exception error){if(error is TargetInvocationException&&error.InnerException!=null)error=error.InnerException;Cases.Add(new{name=name,ok=false,error=error.Message});}
 }
 static void Write(string path,string text){File.WriteAllText(path,text,Utf8);}
 static void Append(string path,string text){File.AppendAllText(path,text,Utf8);}
 static string FileIn(string folder){string file=Path.Combine(folder,"synthetic.jsonl");Write(file,new string('h',256)+"\n");return file;}
 static string Event(DateTime at,string kind,string turn){return Json.Serialize(new{timestamp=at.ToString("o"),type="event_msg",payload=new{type=kind,turn_id=turn}})+"\n";}
 static string Call(DateTime at){return Json.Serialize(new{timestamp=at.ToString("o"),type="response_item",payload=new{type="custom_tool_call",name="exec_command",input="synthetic"}})+"\n";}
 static object Value(object instance,string property){return ChatsType.GetProperty(property).GetValue(instance,null);}
 static void PollChats(object chats,DateTime now,List<object> events){ChatsType.GetMethod("Poll").Invoke(chats,new object[]{now,events});}
 public static int Main(string[] args){
  string target=Path.GetFullPath(args[0]);Root=Path.GetFullPath(args[1]);Directory.CreateDirectory(Root);
  var assembly=Assembly.LoadFrom(target);TailType=assembly.GetType("WhiteDragonEvents.SafeTail",true);ChatsType=assembly.GetType("WhiteDragonEvents.SessionEventRelay+MainChats",true);
  Case("shorter_rewrite_is_read_on_same_poll",delegate(string folder){
   string file=FileIn(folder);using(var tail=new Tail(file,true,0)){Write(file,"new-event\n");var lines=tail.Poll();Require(lines.Count==1&&lines[0]=="new-event","A complete rewritten event was skipped");Require(tail.Poll().Count==0,"Rewritten event was replayed");}
  });
  Case("empty_truncation_then_append_recovers",delegate(string folder){
   string file=FileIn(folder);using(var tail=new Tail(file,true,0)){Write(file,"");Require(tail.Poll().Count==0,"Empty truncation invented an event");Append(file,"later\n");var lines=tail.Poll();Require(lines.Count==1&&lines[0]=="later","Append after an empty truncation was lost");}
  });
  Case("stale_partial_is_discarded_on_rewrite",delegate(string folder){
   string file=FileIn(folder);using(var tail=new Tail(file,true,0)){Append(file,new string('p',128));Require(tail.Poll().Count==0,"Unfinished old line was emitted");Write(file,"fresh\n");var lines=tail.Poll();Require(lines.Count==1&&lines[0]=="fresh","Old partial contaminated or hid the fresh line");}
  });
  Case("oversized_drop_state_clears_on_rewrite",delegate(string folder){
   string file=FileIn(folder);using(var tail=new Tail(file,true,0)){Append(file,new string('x',1048600));Require(tail.Poll().Count==0&&tail.Oversized==1,"Oversized precondition failed");Write(file,"valid\n");var lines=tail.Poll();Require(lines.Count==1&&lines[0]=="valid"&&tail.Oversized==1,"Oversized-line drop state hid the rewritten line");}
  });
  Case("split_utf8_survives_rewrite_boundary",delegate(string folder){
   string file=FileIn(folder);using(var tail=new Tail(file,true,0)){byte[] bytes=Utf8.GetBytes("半条\n");File.WriteAllBytes(file,new byte[]{bytes[0],bytes[1]});Require(tail.Poll().Count==0,"Partial UTF8 line was emitted");using(var output=new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.ReadWrite)){output.Write(bytes,2,bytes.Length-2);}var lines=tail.Poll();Require(lines.Count==1&&lines[0]=="半条","UTF8 codepoint bytes were skipped during reset");}
  });
  Case("repeated_truncations_do_not_duplicate_events",delegate(string folder){
   string file=FileIn(folder);using(var tail=new Tail(file,true,0)){for(int i=0;i<4;i++){Append(file,new string('a',256)+"\n");var longer=tail.Poll();Require(longer.Count==1,"Expanded replacement fixture was not consumed");Write(file,"r"+i+"\n");var shorter=tail.Poll();Require(shorter.Count==1&&shorter[0]=="r"+i,"Repeated rewrite was skipped");Require(tail.Poll().Count==0,"Repeated rewrite was duplicated");}}
  });
  Case("normal_append_and_crlf_are_unchanged",delegate(string folder){
   string file=FileIn(folder);using(var tail=new Tail(file,true,0)){Append(file,"a\r\n\nb\n");var lines=tail.Poll();Require(lines.Count==2&&lines[0]=="a\r"&&lines[1]=="b","Normal append, empty-line or CRLF behavior changed");}
  });
  Case("startup_history_window_still_drops_cut_record",delegate(string folder){
   string file=Path.Combine(folder,"bounded.jsonl");Write(file,"discarded prefix\nvalid\n");using(var tail=new Tail(file,false,10)){var lines=tail.Poll();Require(tail.AtEnd&&lines.Count==1&&lines[0]=="valid","Bounded history cut-record behavior changed");}
  });
  Case("read_budget_remains_bounded_after_rewrite",delegate(string folder){
   string file=Path.Combine(folder,"budget.jsonl");Write(file,new string('h',4194304));using(var tail=new Tail(file,true,0)){
    string line=new string('n',127)+"\n";var rewritten=new StringBuilder();for(int i=0;i<20000;i++)rewritten.Append(line);Write(file,rewritten.ToString());
    var first=tail.Poll();Require(first.Count==16384&&!tail.AtEnd,"First poll did not retain its 2 MiB budget");var second=tail.Poll();Require(first.Count+second.Count==20000&&tail.AtEnd&&tail.Poll().Count==0,"Buffered rewritten events were lost or duplicated");
   }
  });
  Case("rewritten_completion_recovers_idle_without_replay",delegate(string folder){
   DateTime now=DateTime.UtcNow;string project=Path.Combine(folder,"project");string date=Path.Combine(folder,now.ToLocalTime().ToString("yyyy"),now.ToLocalTime().ToString("MM"),now.ToLocalTime().ToString("dd"));Directory.CreateDirectory(date);
   string file=Path.Combine(date,"main.jsonl");string header=Json.Serialize(new{type="session_meta",payload=new{id="synthetic-main",cwd=project,source="vscode",parent_thread_id=(string)null}})+"\n";
   Write(file,header+Event(now.AddSeconds(-2),"task_started","turn-a")+Call(now.AddSeconds(-1))+new string(' ',4096)+"\n");
   using(var chats=(IDisposable)Activator.CreateInstance(ChatsType)){
    var events=new List<object>();ChatsType.GetMethod("Refresh").Invoke(chats,new object[]{folder,now});PollChats(chats,now,events);Require((string)Value(chats,"Status")=="executing"&&(int)Value(chats,"ActiveCount")==1,"Active lifecycle precondition failed");
    Write(file,header+Event(now.AddSeconds(-2),"task_started","turn-a")+Event(now.AddSeconds(1),"task_complete","turn-a"));PollChats(chats,now.AddSeconds(1),events);
    Require((string)Value(chats,"Status")=="idle"&&(int)Value(chats,"ActiveCount")==0,"A shorter completed history retained the old active task");
    Require((int)ChatsType.GetField("CompletionCount").GetValue(chats)==0&&events.Count==0,"Replacement history replayed an event or completion cue");
    Append(file,Event(now.AddSeconds(2),"task_started","turn-b"));PollChats(chats,now.AddSeconds(2),events);Require((string)Value(chats,"Status")=="thinking"&&(int)Value(chats,"ActiveCount")==1,"A fresh task after reset was ignored");
    Append(file,Event(now.AddSeconds(3),"task_complete","turn-b"));PollChats(chats,now.AddSeconds(3),events);Require((string)Value(chats,"Status")=="ready"&&(int)ChatsType.GetField("CompletionCount").GetValue(chats)==1,"A fresh appended completion failed to produce one cue");
    PollChats(chats,now.AddSeconds(4),events);Require((int)ChatsType.GetField("CompletionCount").GetValue(chats)==1,"Fresh completion was replayed");PollChats(chats,now.AddSeconds(16),events);Require((string)Value(chats,"Status")=="idle","Fresh completion failed to settle to idle");
   }
  });
  Case("header_only_rewrite_clears_previous_active_state",delegate(string folder){
   DateTime now=DateTime.UtcNow;string date=Path.Combine(folder,now.ToLocalTime().ToString("yyyy"),now.ToLocalTime().ToString("MM"),now.ToLocalTime().ToString("dd"));Directory.CreateDirectory(date);
   string file=Path.Combine(date,"main.jsonl");string header=Json.Serialize(new{type="session_meta",payload=new{id="synthetic",cwd=folder,source="cli",parent_thread_id=(string)null}})+"\n";
   Write(file,header+Event(now.AddSeconds(-2),"task_started","old")+Call(now.AddSeconds(-1)));
   using(var chats=(IDisposable)Activator.CreateInstance(ChatsType)){
    var events=new List<object>();ChatsType.GetMethod("Refresh").Invoke(chats,new object[]{folder,now});PollChats(chats,now,events);Require((string)Value(chats,"Status")=="executing","Active lifecycle precondition failed");
    Write(file,header);PollChats(chats,now.AddSeconds(1),events);Require((string)Value(chats,"Status")=="idle"&&(int)Value(chats,"ActiveCount")==0,"Header-only replacement retained stale execution");Require((int)ChatsType.GetField("CompletionCount").GetValue(chats)==0&&events.Count==0,"Header-only replacement invented a cue");
   }
  });
  Case("active_replacement_recovers_without_historical_events",delegate(string folder){
   DateTime now=DateTime.UtcNow;string date=Path.Combine(folder,now.ToLocalTime().ToString("yyyy"),now.ToLocalTime().ToString("MM"),now.ToLocalTime().ToString("dd"));Directory.CreateDirectory(date);
   string file=Path.Combine(date,"main.jsonl");string header=Json.Serialize(new{type="session_meta",payload=new{id="synthetic",cwd=folder,source="cli",parent_thread_id=(string)null}})+"\n";
   Write(file,header+Event(now.AddSeconds(-2),"task_started","old")+Call(now.AddSeconds(-1))+new string(' ',4096)+"\n");
   using(var chats=(IDisposable)Activator.CreateInstance(ChatsType)){
    var events=new List<object>();ChatsType.GetMethod("Refresh").Invoke(chats,new object[]{folder,now});PollChats(chats,now,events);
    Write(file,header+Event(now.AddSeconds(1),"task_started","new"));PollChats(chats,now.AddSeconds(1),events);Require((string)Value(chats,"Status")=="thinking"&&(int)Value(chats,"ActiveCount")==1,"Replacement ongoing task did not recover its own phase");Require(events.Count==0,"Replacement task replayed a historical start event");
    Append(file,Event(now.AddSeconds(2),"task_complete","new"));PollChats(chats,now.AddSeconds(2),events);Require((string)Value(chats,"Status")=="ready"&&(int)ChatsType.GetField("CompletionCount").GetValue(chats)==1,"Post-reset same-turn completion failed");
   }
  });
  Case("multi_poll_replacement_does_not_count_history",delegate(string folder){
   DateTime now=DateTime.UtcNow;string date=Path.Combine(folder,now.ToLocalTime().ToString("yyyy"),now.ToLocalTime().ToString("MM"),now.ToLocalTime().ToString("dd"));Directory.CreateDirectory(date);
   string file=Path.Combine(date,"main.jsonl");string header=Json.Serialize(new{type="session_meta",payload=new{id="synthetic",cwd=folder,source="cli",parent_thread_id=(string)null}})+"\n";
   Write(file,header+Event(now.AddSeconds(-2),"task_started","old")+Call(now.AddSeconds(-1))+new string(' ',4194304)+"\n"+Call(now.AddSeconds(-1)));
   using(var chats=(IDisposable)Activator.CreateInstance(ChatsType)){
    var events=new List<object>();ChatsType.GetMethod("Refresh").Invoke(chats,new object[]{folder,now});for(int i=0;i<3;i++)PollChats(chats,now,events);Require((string)Value(chats,"Status")=="executing","Large active history precondition failed");
    var replacement=new StringBuilder(header+Event(now.AddSeconds(-2),"task_started","old")+Event(now.AddSeconds(-1),"task_complete","old"));for(int i=0;i<20000;i++)replacement.Append(new string(' ',127)+"\n");Write(file,replacement.ToString());
    PollChats(chats,now.AddSeconds(1),events);Require((int)ChatsType.GetField("CompletionCount").GetValue(chats)==0&&events.Count==0,"First replacement chunk counted a historical completion");Require((string)Value(chats,"Status")=="idle"&&(int)Value(chats,"ActiveCount")==0,"Incomplete replacement bootstrap was published as active");
    PollChats(chats,now.AddSeconds(2),events);Require((string)Value(chats,"Status")=="idle"&&(int)ChatsType.GetField("CompletionCount").GetValue(chats)==0&&events.Count==0,"Finishing replacement bootstrap replayed history");
   }
  });
  Case("one_rewritten_chat_keeps_other_project_active",delegate(string folder){
   DateTime now=DateTime.UtcNow;string date=Path.Combine(folder,now.ToLocalTime().ToString("yyyy"),now.ToLocalTime().ToString("MM"),now.ToLocalTime().ToString("dd"));Directory.CreateDirectory(date);
   string a=Path.Combine(date,"a.jsonl"),b=Path.Combine(date,"b.jsonl");
   string ha=Json.Serialize(new{type="session_meta",payload=new{id="a",cwd=Path.Combine(folder,"a"),source="cli",parent_thread_id=(string)null}})+"\n";
   string hb=Json.Serialize(new{type="session_meta",payload=new{id="b",cwd=Path.Combine(folder,"b"),source="cli",parent_thread_id=(string)null}})+"\n";
   Write(a,ha+Event(now.AddSeconds(-3),"task_started","a")+Call(now.AddSeconds(-2))+new string(' ',4096)+"\n");Write(b,hb+Event(now.AddSeconds(-1),"task_started","b"));
   using(var chats=(IDisposable)Activator.CreateInstance(ChatsType)){
    var events=new List<object>();ChatsType.GetMethod("Refresh").Invoke(chats,new object[]{folder,now});PollChats(chats,now,events);Require((int)Value(chats,"ActiveCount")==2,"Concurrent-project precondition failed");
    Write(a,ha+Event(now.AddSeconds(-3),"task_started","a")+Event(now.AddSeconds(1),"task_complete","a"));PollChats(chats,now.AddSeconds(1),events);Require((int)Value(chats,"ActiveCount")==1&&(string)Value(chats,"Status")=="thinking","Resetting one chat hid or changed another active project");Require((int)ChatsType.GetField("CompletionCount").GetValue(chats)==0,"Resetting one chat invented an aggregate completion");
    Append(b,Event(now.AddSeconds(2),"task_complete","b"));PollChats(chats,now.AddSeconds(2),events);Require((int)Value(chats,"ActiveCount")==0&&(string)Value(chats,"Status")=="ready"&&(int)ChatsType.GetField("CompletionCount").GetValue(chats)==1,"Other project's fresh completion was lost after a reset");
   }
  });
  bool ok=true;int passed=0;foreach(var item in Cases){bool value=(bool)item.GetType().GetProperty("ok").GetValue(item,null);ok&=value;if(value)passed++;}
  string report=Json.Serialize(new{ok=ok,target_sha256=Hash(target),passed=passed,total=Cases.Count,cases=Cases,scope="Exact loaded relay binary; synthetic files only; detects shrink below prior read position; no rotation or same-length replacement claim"});
  File.WriteAllText(Path.Combine(Root,"tail-recovery-review.json"),report,Utf8);Console.WriteLine(report);return ok?0:1;
 }
}
