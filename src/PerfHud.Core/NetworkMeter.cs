using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PerfHud.Core;
public sealed class Ring<T>(int capacity){
    readonly T[] items=new T[capacity];int next,count;
    public void Add(T item){items[next]=item;next=(next+1)%capacity;count=Math.Min(count+1,capacity);}
    public T[] Snapshot(int maxPoints=int.MaxValue){int size=Math.Min(count,maxPoints);var a=new T[size];for(int i=0;i<size;i++)a[i]=items[(next-size+i+capacity)%capacity];return a;}
}
public sealed class Baseline {
    long down,up; double time=double.NaN;
    public (long d,long u,double seconds)? Step(long d,long u,double t){
        var dt=t-time;var oldD=down;var oldU=up;down=d;up=u;time=t;
        return dt>0 && dt<=30 && d>=oldD && u>=oldU?(d-oldD,u-oldU,dt):null;
    }
}
public static class Format{
    public static double Ema(double last,double raw,double alpha)=>double.IsFinite(last)?last+(raw-last)*alpha:raw;
    public static string Bytes(double b,bool rate=false){
        if(!double.IsFinite(b))return "—";
        var units=rate?new[]{"KiB/s","MiB/s","GiB/s","TiB/s"}:new[]{"B","KiB","MiB","GiB","TiB"};if(rate)b/=1024;
        int i=0;while(b>=1024 && i<units.Length-1){b/=1024;i++;}return b.ToString(b>=100?"0":b<1 && b>0?"0.00":"0.0")+" "+units[i];
    }
    public static string Number(double v,string unit,string pattern="0")=>double.IsFinite(v)?v.ToString(pattern)+unit:"—";
}
public sealed record NetPoint(DateTime Time,double Down,double Up,double RawDown=double.NaN,double RawUp=double.NaN);
public sealed record NetView(NetPoint Current,string Name,string Gateway,long SessionDown,long SessionUp,Totals Today,double PeakDown,double PeakUp);
public sealed class Totals{public DateTime Date{get;set;}=DateTime.Today;public long Down{get;set;}public long Up{get;set;}public double PeakDown{get;set;}public double PeakUp{get;set;}}
public sealed class NetworkMeter {
    [DllImport("iphlpapi.dll")]static extern int GetBestInterface(uint dest,out int index);
    static readonly string path=Path.Combine(Settings.Dir,"traffic.json");
    readonly Dictionary<string,Baseline> baselines=new();
    NetworkInterface[] cards=[];string key="",name="等待网卡",gateway="";long discovery=-100000,save;long sessionD,sessionU;double peakD,peakU,d=double.NaN,u=double.NaN;
    Totals today=new();
    public NetworkMeter(){try{today=JsonSerializer.Deserialize<Totals>(File.ReadAllText(path))??new();}catch{}}
    public void Rebase(){baselines.Clear();discovery=-100000;d=u=double.NaN;}
    public static NetworkInterface[] Available()=>NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.OperationalStatus==OperationalStatus.Up).ToArray();
    public void ResetPeaks(bool currentDay){if(currentDay){today.PeakDown=today.PeakUp=0;Flush();}else peakD=peakU=0;}
    public void Flush()=>Settings.Atomic(path,JsonSerializer.Serialize(today,Settings.Json));
    public NetView Read(Settings c){
        long now=Environment.TickCount64;string selection=string.Join("|",c.network.interfaces);
        if(now-discovery>=5000 || selection!=key){
            var all=Available();
            if(selection.Length>0)cards=all.Where(n=>c.network.interfaces.Contains(n.Id)).ToArray();
            else{GetBestInterface(0x01010101,out int index);cards=all.Where(n=>n.Supports(NetworkInterfaceComponent.IPv4)&&n.GetIPProperties().GetIPv4Properties().Index==index).Take(1).ToArray();}
            gateway=cards.SelectMany(n=>n.GetIPProperties().GatewayAddresses).Select(x=>x.Address.ToString()).FirstOrDefault()??"";
            name=cards.Length==0?"无可用路由":string.Join(" + ",cards.Select(n=>n.Name));
            foreach(string id in baselines.Keys.Except(cards.Select(n=>n.Id)).ToArray())baselines.Remove(id);
            discovery=now;key=selection;
        }
        double rd=0,ru=0;long dd=0,du=0;bool valid=cards.Length>0;
        var date=DateTime.Now;bool crossed=today.Date!=date.Date;if(crossed)today=new(){Date=date.Date};
        foreach(var n in cards){try{
            var s=n.GetIPStatistics();if(!baselines.TryGetValue(n.Id,out var baseLine))baselines[n.Id]=baseLine=new();
            var delta=baseLine.Step(s.BytesReceived,s.BytesSent,Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency);
            if(delta is {} v){rd+=v.d/v.seconds;ru+=v.u/v.seconds;dd+=v.d;du+=v.u;}else valid=false;
        }catch{baselines.Remove(n.Id);valid=false;discovery=-100000;}}
        sessionD+=dd;sessionU+=du;if(c.network.trackTraffic&&!crossed){today.Down+=dd;today.Up+=du;}
        d=valid?Format.Ema(d,rd,c.sampling.emaAlpha):double.NaN;u=valid?Format.Ema(u,ru,c.sampling.emaAlpha):double.NaN;
        if(valid){peakD=Math.Max(peakD,rd);peakU=Math.Max(peakU,ru);if(c.network.trackTraffic){today.PeakDown=Math.Max(today.PeakDown,rd);today.PeakUp=Math.Max(today.PeakUp,ru);}}
        if(now-save>=60000){Flush();save=now;}
        return new(new(date,d,u,valid?rd:double.NaN,valid?ru:double.NaN),name,gateway,sessionD,sessionU,new(){Date=today.Date,Down=today.Down,Up=today.Up,PeakDown=today.PeakDown,PeakUp=today.PeakUp},peakD,peakU);
    }
}

