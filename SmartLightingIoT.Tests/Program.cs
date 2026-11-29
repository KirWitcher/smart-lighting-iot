using Microsoft.EntityFrameworkCore;
using SmartLightingIoT.Algorithms;
using SmartLightingIoT.Models;
using SmartLightingIoT.Persistence;
using SmartLightingIoT.Services;
using SmartLightingIoT.Experiments;
using System.Text.Json;
var output = Path.GetFullPath(args.FirstOrDefault() ?? "artifacts/tests"); Directory.CreateDirectory(output);
var results = new List<object>(); int failed = 0;
void Check(string id, string name, Action test)
{
    try { test(); results.Add(new { id, name, status = "passed" }); Console.WriteLine($"PASS {id}: {name}"); }
    catch(Exception e) { failed++; results.Add(new { id, name, status = "failed", error = e.Message }); Console.WriteLine($"FAIL {id}: {e.Message}"); }
}
void Assert(bool ok, string why = "Assertion failed") { if (!ok) throw new Exception(why); }
var methods = new IControlStrategy[] { new ThresholdStrategy(), new ProportionalStrategy(), new FuzzyMamdaniStrategy() };
var factory = new TestFactory(new DbContextOptionsBuilder<LightingDb>().UseSqlite($"Data Source={Path.Combine(output, "test-"+Guid.NewGuid()+".db")}").Options);
using(var db=factory.CreateDbContext()) db.Database.EnsureCreated();
var clock = new TestClock(); var service = new LightingService(factory, methods, new SimulatedLuminaireAdapter(),clock);
service.CreateZone("z", "Тест"); service.CreateZone("other", "Інша зона");
SensorMessage M(double value=200, MeasurementType type=MeasurementType.Illuminance, string? id=null, DateTimeOffset? time=null, double confidence=.95) => new(id??Guid.NewGuid().ToString(),"z",$"z_{type}",type,value,time??clock.GetUtcNow(),confidence);
Check("UT-01","Від’ємна освітленість відхилена",()=>Assert(service.Receive(M(-1)).Observation!.Quality==QualityStatus.Invalid));
Check("UT-02","Застарілий timestamp не змінює зону",()=>{var r=service.Receive(M(500,time:clock.GetUtcNow().AddSeconds(-31)));Assert(r.Observation!.Quality==QualityStatus.Stale&&r.Decision==null&&service.GetZone("z")!.MeasuredLux==0);});
Check("UT-03","Повтор не створює спостереження чи команду",()=>{var m=M();service.Receive(m);int o=service.Observations().Count,d=service.Decisions().Count;Assert(service.Receive(m).Observation!.Quality==QualityStatus.Duplicate);Assert(service.Observations().Count==o&&service.Decisions().Count==d);});
Check("UT-04","Гістерезис і граничні значення",()=>{var s=methods[0];Assert(s.Calculate(new(400,360,360,20,1)).BrightnessPercent==20);Assert(s.Calculate(new(400,359,359,20,1)).BrightnessPercent==100);Assert(s.Calculate(new(400,441,441,20,1)).BrightnessPercent==0);});
Check("UT-05","Пропорційний регулятор: знак, крок і насичення",()=>{var s=methods[1];Assert(s.Calculate(new(400,0,0,90,1)).BrightnessPercent==100);Assert(s.Calculate(new(400,1000,1000,10,1)).BrightnessPercent==0);Assert(s.Calculate(new(400,400,400,42,1)).BrightnessPercent==42);});
Check("UT-06","Mamdani: межі, скінченність і напрямок",()=>{var s=methods[2];foreach(var lux in new[]{0d,320,360,400,440,480,800,200000})foreach(var c in new[]{0d,.25,.55,.95,1}){var r=s.Calculate(new(400,lux,lux,50,c));Assert(double.IsFinite(r.BrightnessPercent)&&r.BrightnessPercent is >=0 and <=100);}Assert(s.Calculate(new(400,100,100,50,1)).BrightnessPercent>50);Assert(s.Calculate(new(400,800,800,50,1)).BrightnessPercent<50);});
Check("UT-07","Невідомий сенсор не керує зоною",()=>Assert(service.Receive(M() with {SensorId="missing"}).Observation!.Quality==QualityStatus.Invalid));
Check("UT-08","Сенсор іншої зони відхилено",()=>Assert(service.Receive(M() with {SensorId="other_Illuminance"}).Observation!.Quality==QualityStatus.Invalid));
Check("UT-09","Невідомий тип, майбутній час та некоректна присутність",()=>{Assert(service.Receive(M(type:(MeasurementType)99)).Observation!.Quality==QualityStatus.Invalid);Assert(service.Receive(M(time:clock.GetUtcNow().AddSeconds(6))).Observation!.Quality==QualityStatus.Invalid);Assert(service.Receive(M(2,MeasurementType.Occupancy)).Observation!.Quality==QualityStatus.Invalid);});
Check("UT-10","Порушення хронології не перезаписує стан",()=>{service.Receive(M(230));var r=service.Receive(M(10,time:clock.GetUtcNow().AddSeconds(-1)));Assert(r.Observation!.Quality==QualityStatus.Stale&&service.GetZone("z")!.MeasuredLux==230);});
Check("IT-01","Окремий підтверджений ACK",()=>{service.Receive(M(1,MeasurementType.Occupancy));service.Receive(M());var d=service.Manual("z",new(70,1))!;Assert(d.Status=="simulated-ack"&&d.AcknowledgedBrightness==70&&service.GetZone("z")!.ConfirmedBrightnessPercent==70);});
Check("IT-02","Timeout не підтверджує виконання",()=>{service.Configure("z",z=>z.AdapterMode="timeout");var d=service.Manual("z",new(40,1))!;Assert(d.Status=="simulated-timeout"&&d.AcknowledgedBrightness==null&&service.GetZone("z")!.ConfirmedBrightnessPercent==70);});
Check("IT-03","Reject зберігає останній ACK",()=>{service.Configure("z",z=>z.AdapterMode="reject");var d=service.Manual("z",new(45,1))!;Assert(d.Status=="simulated-reject"&&service.GetZone("z")!.ConfirmedBrightnessPercent==70);service.Configure("z",z=>z.AdapterMode="ack");});
Check("FT-03","Ручний режим захищено від автоматичного",()=>{service.Manual("z",new(60,1));service.Receive(M(700));Assert(service.GetZone("z")!.ConfirmedBrightnessPercent==60);});
Check("FT-04","Прострочення ручного режиму без нових подій",()=>{clock.Advance(61);service.Tick();Assert(service.GetZone("z")!.ManualUntil==null&&service.GetZone("z")!.State=="degraded"&&service.GetZone("z")!.ConfirmedBrightnessPercent==60);});
Check("FT-06","Повернення автоматичного режиму з актуальними даними",()=>{service.Receive(M());service.Receive(M(1,MeasurementType.Occupancy));service.Manual("z",new(40,1));clock.Advance(50);service.Receive(M());clock.Advance(11);service.Tick();Assert(service.GetZone("z")!.ManualUntil==null&&service.GetZone("z")!.State=="automatic");});
Check("UT-11","Затримка вимкнення за присутності",()=>{service.Configure("z",z=>z.VacancyDelaySeconds=10);service.Receive(M(0,MeasurementType.Occupancy));Assert(service.GetZone("z")!.Occupied==true);clock.Advance(10);service.Receive(M());service.Tick();Assert(service.GetZone("z")!.Occupied==false&&service.GetZone("z")!.ConfirmedBrightnessPercent==0);});
Check("UT-12","Низька довіра блокує автоматичне регулювання",()=>{service.Receive(M(1,MeasurementType.Occupancy));Assert(service.Receive(M(100,confidence:.1)).Decision!.Status=="degraded");});
Check("IT-04","Новий сервіс відновлює історію та дедуплікацію",()=>{var m=M();service.Receive(m);var s2=new LightingService(factory,methods,new SimulatedLuminaireAdapter(),clock);Assert(s2.GetZone("z")!.MeasuredLux==200);Assert(s2.Observations().Count>0);Assert(s2.Receive(m).Observation!.Quality==QualityStatus.Duplicate);});
Check("UT-13","Невалідна конфігурація відхиляється атомарно",()=>{try{service.Configure("z",z=>z.TargetLux=-1);throw new Exception("Accepted invalid target");}catch(ArgumentException){}Assert(service.GetZone("z")!.TargetLux==400);});
var runner=new ExperimentRunner(methods);
Check("EX-01","Відтворюваність та ізоляція експерименту",()=>{var scenario=ExperimentSuite.Create("S2",42);var a=JsonSerializer.Serialize(runner.Run(scenario,new()));var b=JsonSerializer.Serialize(runner.Run(scenario,new()));Assert(a==b);Assert(service.GetZone("z")!.TargetLux==400);});
Check("EX-02","Аналітичний еталон енергії порожньої зони",()=>{var r=runner.Run([new(0,200,false,1),new(3600,200,false,1)],new());foreach(var m in r.Metrics)Assert(Math.Abs(m.EstimatedEnergyWh-1)<1e-9&&m.OccupiedMaeLux==0&&m.Commands==0);});
Check("EX-03","S4: жодної нової команди в degraded",()=>{var r=runner.Run(ExperimentSuite.Create("S4",1),new());foreach(var trace in r.Traces.Values)for(int i=1;i<trace.Count;i++)if(trace[i].Status=="degraded")Assert(trace[i].RequestedBrightness==trace[i-1].RequestedBrightness);});
Check("EX-04","Некоректні дані досліду відхиляються",()=>{try{runner.Run([new(0,-1,true,1),new(10,0,true,1)],new());throw new Exception("Accepted invalid scenario");}catch(ArgumentException){};});
Check("IT-05","Незалежність зон",()=>Assert(service.GetZone("other")!.MeasuredLux==0&&service.GetZone("other")!.ConfirmedBrightnessPercent==0));
Check("UT-14","Зайнятість стає unknown навіть у degraded",()=>{clock.Advance(301);service.Tick();Assert(service.GetZone("z")!.Occupied==null);});
var result=new {timestamp=DateTimeOffset.UtcNow,version="1.0.0",passed=results.Count-failed,failed,skipped=0,tests=results};
File.WriteAllText(Path.Combine(output,"results.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions {WriteIndented=true}));
Console.WriteLine($"RESULT: {results.Count-failed} passed / {failed} failed / 0 skipped");
Environment.ExitCode=failed==0?0:1;
sealed class TestFactory(DbContextOptions<LightingDb> options):IDbContextFactory<LightingDb>{public LightingDb CreateDbContext()=>new(options);}
sealed class TestClock:TimeProvider{private DateTimeOffset now=new(2026,11,29,12,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>now;public void Advance(int seconds)=>now=now.AddSeconds(seconds);}
