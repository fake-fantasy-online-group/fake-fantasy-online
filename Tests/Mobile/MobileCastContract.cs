using System;
using FakeFantasyOnline.Presentation.ReferenceAssets;
using UnityEngine;
class MobileCastContract {
 static int checks;
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;}
 static void Clean(){CombatWorld.I=new CombatWorld();NetClient.I=new NetClient();PlayerController.I=new PlayerController();TargetSelect.CurrentSourceForIndependentRuntime=null;SocialClient.Party.Clear();SocialClient.SelectedMemberId=0;AuthoritativeProfessionSkill.Enabled=false;AuthoritativeProfessionSkill.Learned=true;AuthoritativeProfessionSkill.Value=new Behavior();Win05.Info=new Win05.SkInfo();CombatWorld.TrapPick=0;UITip.Last=null;UITip.Shows=0;PlayerController.Walkable=true;CharData.hp=100;}
 static MonsterEntity Monster(int id,float x,float y=0){var m=new MonsterEntity{id=id,worldX=x,worldY=y};CombatWorld.I.monsters[id]=m;return m;}
 static RemotePlayer Player(int id,float x,bool dead=false){var p=new RemotePlayer{id=id,worldX=x,IsDead=dead};CombatWorld.I.players[id]=p;SocialClient.Party.Add(id);return p;}
 static void Unchanged(string context){Check(CombatWorld.I.pendSkillId==702&&CombatWorld.I.pendGroundSkill==703&&CombatWorld.I.queuedSkillId==704&&!CombatWorld.I.autoAttacking&&CombatWorld.I.SelectionChanges==0&&CombatWorld.I.Approaches==0&&PlayerController.I.ManualMoving&&PlayerController.I.Stops==0&&PlayerController.I.MoveRequests==0&&NetClient.PendingCastSkill==701&&NetClient.PendingCastGround.x==33,context+" no approach, queue, selection, autoattack or movement side effects");}
 static int Main(){
 Clean();var near=Monster(1,10);var selected=Monster(2,90);TargetSelect.CurrentSourceForIndependentRuntime=selected;
 Check(CombatWorld.TryMobileSkillTarget(42,100,true,out int id,out _)&&id==2,"legal selected preferred over nearest");Unchanged("aim selected");
 selected.worldX=101;Check(CombatWorld.TryMobileSkillTarget(42,100,true,out id,out _)&&id==1,"out of range selected falls back");Check(!CombatWorld.TryMobileSkillTarget(42,100,false,out id,out _)&&id==0,"nearest disabled");
 selected.hp=0;near.NoAttack=true;Check(!CombatWorld.TryMobileUnitCast(42,100,true)&&NetClient.I.Uses==0,"no legal target no cast");Unchanged("failed unit");
 near.NoAttack=false;Check(CombatWorld.TryMobileUnitCast(42,100,true)&&NetClient.I.LastId==1,"unit direct send");Unchanged("unit success");
 near.gameObject.activeInHierarchy=false;Check(!CombatWorld.TryMobileUnitCast(42,100,true),"inactive nearest excluded");
 Clean();near=Monster(4,100);Check(CombatWorld.TryMobileSkillTarget(42,100,true,out id,out _)&&id==4,"exact edge legal");near.worldX=100.01f;Check(!CombatWorld.TryMobileSkillTarget(42,100,true,out id,out _),"strict outside edge rejected");Unchanged("strict range");
 Clean();near=Monster(8,20);Monster(3,-20);Check(CombatWorld.TryMobileSkillTarget(42,100,true,out id,out _)&&id==3,"ties stable by id");
 Clean();AuthoritativeProfessionSkill.Enabled=true;AuthoritativeProfessionSkill.Value.TargetEnemy=false;AuthoritativeProfessionSkill.Value.TargetTeam=true;var mate=Player(10,50);TargetSelect.CurrentSourceForIndependentRuntime=mate;
 Check(CombatWorld.TryMobileUnitCast(42,999,true)&&NetClient.I.LastId==10,"party friendly legal");mate.worldX=101;Check(!CombatWorld.TryMobileUnitCast(42,999,true),"authority range overrides caller");mate.worldX=50;mate.IsDead=true;Check(!CombatWorld.TryMobileUnitCast(42,999,true),"ordinary friendly rejects dead");AuthoritativeProfessionSkill.Value.AllowsDeadTarget=true;AuthoritativeProfessionSkill.Value.DeadTargetOnly=true;Check(CombatWorld.TryMobileUnitCast(42,999,true),"resurrection accepts dead teammate");mate.IsDead=false;Check(!CombatWorld.TryMobileUnitCast(42,999,true),"resurrection rejects live teammate");mate.IsDead=true;SocialClient.Party.Clear();Check(!CombatWorld.TryMobileUnitCast(42,999,true),"resurrection rejects nonparty");Unchanged("friendly and resurrection");
 Clean();AuthoritativeProfessionSkill.Enabled=true;AuthoritativeProfessionSkill.Value.InputMode="point";near=Monster(7,80);Check(CombatWorld.TryMobileSkillTarget(42,500,true,out id,out _),"point initial aim valid");near.worldX=101;Check(!CombatWorld.TryMobileGroundCast(42,80,0,500,false,id)&&NetClient.I.GroundUses==0,"target moved outside before commit");near.worldX=80;near.hp=0;Check(!CombatWorld.TryMobileGroundCast(42,80,0,500,false,id),"target died before commit");Check(CombatWorld.TryMobileGroundCast(42,500,0,500,false)&&NetClient.I.X==100,"manual empty ground clamps and casts");Unchanged("point casts");
 Check(CombatWorld.TryMobileGroundCast(42,1000,1000,500,false),"diagonal manual point commits");Check(NetClient.I.X*NetClient.I.X+NetClient.I.Y*NetClient.I.Y<=10000,"rounded ground stays strictly in range");
 AuthoritativeProfessionSkill.Value.InputMode="direction";Check(CombatWorld.TryMobileGroundCast(42,300,400,100,true)&&NetClient.I.X==300&&NetClient.I.Y==400,"manual direction preserves orientation");Unchanged("direction");
 // Regression: assassin multi-throw (10206) aims a caster-centered cone. Its
 // authored cast distance is 50, while the cone reaches 500 pixels.
 Clean();AuthoritativeProfessionSkill.Enabled=true;AuthoritativeProfessionSkill.Value.InputMode="direction";AuthoritativeProfessionSkill.Value.CastDistance=50;AuthoritativeProfessionSkill.Value.Area.Radius=500;
 near=Monster(1,100);selected=Monster(2,400);TargetSelect.CurrentSourceForIndependentRuntime=selected;
 Check(CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out var point)&&id==2,"multi-throw selected inside cone beyond cast distance acquired");
 Check(CombatWorld.TryMobileGroundCast(10206,(int)point.x,(int)point.y,50,true,id)&&NetClient.I.X==400&&NetClient.I.LastId==0,"multi-throw smart release sends orientation, not entity cast");Unchanged("multi-throw selected");
 selected.worldX=501;Check(CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out point)&&id==1,"multi-throw invalid selected falls back to nearest inside cone");
 near.worldX=500;Check(CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out point)&&id==1,"multi-throw cone boundary included");
 near.worldX=500.01f;Check(!CombatWorld.TryMobileGroundCast(10206,500,0,50,true,id),"multi-throw revalidates moved target against cone reach");
 Check(!CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out point),"multi-throw outside cone no target");Unchanged("multi-throw outside cone");
 near.worldX=400;AuthoritativeProfessionSkill.Value.Area.Radius=300;Check(!CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out point),"current rank or equipment cone radius is refreshed");
 AuthoritativeProfessionSkill.Value.Area.Radius=500;Check(CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out point),"multi-throw current cone target reacquired");near.hp=0;Check(!CombatWorld.TryMobileGroundCast(10206,400,0,50,true,id),"multi-throw dead target rejected at commit");
 near.hp=100;AuthoritativeProfessionSkill.Value.Area.Length=200;Check(!CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out point),"direction rectangle uses length rather than cone radius");near.worldX=200;Check(CombatWorld.TryMobileSkillTarget(10206,50,true,out id,out point),"direction rectangle centerline boundary included");
 Check(CombatWorld.TryMobileGroundCast(10206,900,700,50,true)&&NetClient.I.X==900&&NetClient.I.Y==700,"manual direction remains unmodified even outside target reach");Unchanged("direction footprint range");
 Clean();AuthoritativeProfessionSkill.Enabled=true;AuthoritativeProfessionSkill.Value.InputMode="trapEntity";CombatWorld.TrapPick=9;CombatWorld.I.trapObj[9]=new GameObject();CombatWorld.I.trapPos[9]=new Vector3(-4.5f,5);Check(CombatWorld.TryMobileTrapCast(42,50,0,100)&&NetClient.I.LastId==9,"visible inrange trap casts by id");CombatWorld.I.trapPos[9]=new Vector3(-3,5);Check(!CombatWorld.TryMobileTrapCast(42,200,0,100),"outside trap rejected");CombatWorld.I.trapPos[9]=new Vector3(-4.5f,5);CombatWorld.I.trapObj[9].activeInHierarchy=false;Check(!CombatWorld.TryMobileTrapCast(42,50,0,100),"invisible trap rejected");Unchanged("trap");
 Clean();AuthoritativeProfessionSkill.Enabled=true;AuthoritativeProfessionSkill.Learned=false;Monster(1,20);Check(!CombatWorld.TryMobileUnitCast(42,100,true)&&!CombatWorld.TryMobileGroundCast(42,10,0,100,false),"unlearned refuses all");Unchanged("unlearned");
 Clean();AuthoritativeProfessionSkill.Enabled=true;AuthoritativeProfessionSkill.Value.InputMode="trapEntity";Monster(1,5);Check(!CombatWorld.TryMobileSkillTarget(42,100,true,out id,out _),"trapEntity never chooses unit");
 CombatWorld.I.trapObj[20]=new GameObject();CombatWorld.I.trapPos[20]=new Vector3(-4.8f,5);CombatWorld.I.trapObj[21]=new GameObject();CombatWorld.I.trapPos[21]=new Vector3(-4.9f,5);Check(CombatWorld.TryMobileNearestTrapCast(42,100)&&NetClient.I.LastId==21,"smart trap chooses nearest visible legal object");CombatWorld.I.trapObj[21].activeInHierarchy=false;Check(CombatWorld.TryMobileNearestTrapCast(42,100)&&NetClient.I.LastId==20,"smart trap excludes invisible nearer object");CombatWorld.I.trapPos[20]=new Vector3(-3,5);Check(!CombatWorld.TryMobileNearestTrapCast(42,100),"smart trap empty legal set refuses");Unchanged("smart trap");
 Clean();AuthoritativeProfessionSkill.Enabled=true;AuthoritativeProfessionSkill.Value.TargetSelf=true;Check(CombatWorld.TryMobileUnitCastAt(42,0,0,100)&&NetClient.I.LastId==0,"manual friendly can target own feet");CharData.hp=0;Check(!CombatWorld.TryMobileUnitCastAt(42,0,0,100),"dead self is not friendly manual target");CharData.hp=100;Unchanged("self target");

 // ---- Smart-cast tap fallbacks (mobile, smart cast ON, no drag) ----
 var east=new Vector2(1,0);var south=new Vector2(0,1);
 // 1. Assassin place trap (EffectPlaceTrap: point + self fallback). TargetEnemy is not required.
 Clean();AuthoritativeProfessionSkill.Enabled=true;var b=AuthoritativeProfessionSkill.Value;b.InputMode="point";b.SelfFallback=true;b.TargetEnemy=false;b.CastDistance=75;b.Area.Radius=40;
 Check(CombatWorld.MobilePlacesTrap(10213,false)&&!CombatWorld.MobileBlinks(10213,false),"place trap classified from authority");
 near=Monster(1,30);selected=Monster(2,0,60);TargetSelect.CurrentSourceForIndependentRuntime=selected;
 Check(CombatWorld.TryMobileSmartGroundCast(10213,75,false,false,false,east)&&NetClient.I.GroundUses==1&&NetClient.I.X==0&&NetClient.I.Y==60,"trap at selected monster's feet");
 selected.worldY=80;Check(CombatWorld.TryMobileSmartGroundCast(10213,75,false,false,false,east)&&NetClient.I.X==30&&NetClient.I.Y==0,"trap falls back to nearest monster inside trap distance");
 Monster(3,-30);Check(CombatWorld.TryMobileSmartGroundCast(10213,75,false,false,false,east)&&NetClient.I.X==30,"trap nearest ties by id");
 CombatWorld.I.monsters.Remove(3);near.NoAttack=true;Player(9,10);Check(CombatWorld.TryMobileSmartGroundCast(10213,75,false,false,false,east)&&NetClient.I.X==0&&NetClient.I.Y==0&&NetClient.I.LastId==0,"no legal monster: trap at own feet, never at a teammate");
 near.NoAttack=false;near.worldX=75.4f;Check(CombatWorld.TryMobileSmartGroundCast(10213,75,false,false,false,east)&&NetClient.I.X==0,"monster just outside trap distance ignored");Unchanged("trap fallback");
 Clean();Win05.Info.canEnemy=0;Monster(4,50);Check(CombatWorld.MobilePlacesTrap(10214,true)&&CombatWorld.TryMobileSmartGroundCast(10214,150,false,true,false,east)&&NetClient.I.X==50,"legacy 放置 trap uses monster feet too");
 // 2. Phantom 10432 (EffectTeleportPoint: point required, self only, no area).
 Clean();AuthoritativeProfessionSkill.Enabled=true;b=AuthoritativeProfessionSkill.Value;b.InputMode="point";b.PointRequired=true;b.TargetSelf=true;b.TargetEnemy=false;b.CastDistance=500;b.Area.Radius=0;b.Area.Shape="none";
 Time.unscaledTime=10;Monster(1,100);Check(CombatWorld.MobileBlinks(10432,false)&&!CombatWorld.MobilePlacesTrap(10432,false),"phantom classified as blink");
 Check(CombatWorld.TryMobileSmartGroundCast(10432,500,false,false,false,new Vector2(0,-2))&&NetClient.I.X==0&&NetClient.I.Y==-500&&PlayerController.LastWalkProbe.y==-500,"phantom blinks to max distance along stick/facing, ignoring monsters");
 Time.unscaledTime=11;CombatWorld.ObserveMobileSkillNotice("距离目标太远。");Check(UITip.Shows==0,"unrelated server text ignored");
 CombatWorld.ObserveMobileSkillNotice(CombatWorld.MobileServerNoTargetText);Check(UITip.Last==CombatWorld.MobileBlinkUnreachableTip&&UITip.Shows==1,"server NoTarget after blink tips");
 CombatWorld.ObserveMobileSkillNotice(CombatWorld.MobileServerNoTargetText);Check(UITip.Shows==1,"NoTarget tip consumed once");
 Time.unscaledTime=0;CombatWorld.TryMobileSmartGroundCast(10432,500,false,false,false,east);Time.unscaledTime=3.5f;CombatWorld.ObserveMobileSkillNotice(CombatWorld.MobileServerNoTargetText);Check(UITip.Shows==1,"stale blink window does not tip");
 CombatWorld.ObserveMobileSkillNotice(CombatWorld.MobileServerNoTargetText);Check(UITip.Shows==1,"no pending blink (desktop) never tips");
 int sends=NetClient.I.GroundUses;PlayerController.Walkable=false;Check(!CombatWorld.TryMobileSmartGroundCast(10432,500,false,false,false,east)&&NetClient.I.GroundUses==sends&&UITip.Last==CombatWorld.MobileBlinkUnreachableTip&&UITip.Shows==2,"predicted unwalkable landing tips and does not send");Unchanged("phantom");
 b.Area.Shape="circle";b.Area.Radius=120;PlayerController.Walkable=true;Check(!CombatWorld.MobileBlinks(10327,false),"10327 reveal-point variant (circle area) is not a blink");
 // 8. 10327 variant: self -> point required at runtime still gets ground fallbacks.
 b.CastDistance=600;b.TargetEnemy=false;Check(CombatWorld.TryMobileSmartGroundCast(10327,600,false,false,false,south)&&NetClient.I.X==0&&NetClient.I.Y==600,"runtime point variant without enemy goes to far facing point");
 Clean();Win05.Info.canEnemy=0;Check(CombatWorld.MobileBlinks(10432,true)&&CombatWorld.TryMobileSmartGroundCast(10432,500,false,false,true,east)&&NetClient.I.X==500,"legacy 移动至指定 blink");
 // 3. Direction without a nearby enemy: toward stick/facing.
 Clean();AuthoritativeProfessionSkill.Enabled=true;b=AuthoritativeProfessionSkill.Value;b.InputMode="direction";b.CastDistance=50;b.Area.Radius=500;
 Check(CombatWorld.TryMobileSmartGroundCast(10206,50,true,false,false,south)&&NetClient.I.X==0&&NetClient.I.Y==500&&NetClient.I.LastId==0,"direction tap without enemy aims along facing at footprint reach");
 Monster(1,300);Check(CombatWorld.TryMobileSmartGroundCast(10206,50,true,false,false,south)&&NetClient.I.X==300&&NetClient.I.Y==0,"direction tap still prefers a target inside the footprint");
 Check(!CombatWorld.TryMobileSmartGroundCast(10206,50,false,false,false,south),"input mode mismatch refused");Unchanged("direction fallback");
 Clean();b=AuthoritativeProfessionSkill.Value;b.InputMode="direction";Check(CombatWorld.TryMobileSmartGroundCast(10005,100,true,false,false,east)&&NetClient.I.X==500,"legacy direction tap uses resolved footprint (stub radius)");
 // 4. Ground skill without enemy in range.
 Clean();AuthoritativeProfessionSkill.Enabled=true;b=AuthoritativeProfessionSkill.Value;b.InputMode="point";b.CastDistance=300;b.Area.Radius=100;
 near=Monster(1,350);Check(CombatWorld.TryMobileSmartGroundCast(42,300,false,false,false,south)&&NetClient.I.X==300&&NetClient.I.Y==0,"monster within range+radius: landing clamped to range edge");
 near.worldX=400.5f;Check(CombatWorld.TryMobileSmartGroundCast(42,300,false,false,false,south)&&NetClient.I.X==0&&NetClient.I.Y==300,"nothing in reach: long-range ground goes to far facing point");
 near.worldX=100;Check(CombatWorld.TryMobileSmartGroundCast(42,300,false,false,false,south)&&NetClient.I.X==100,"in-range monster still uses normal target");
 CombatWorld.I.monsters.Clear();b.CastDistance=100;Check(CombatWorld.TryMobileSmartGroundCast(10413,100,false,false,false,south)&&NetClient.I.X==0&&NetClient.I.Y==0,"short-range 10413 (range 100) without monster lands at own feet");
 b.CastDistance=CombatWorld.MobileShortRangeFeetPx;Check(CombatWorld.TryMobileSmartGroundCast(42,150,false,false,false,south)&&NetClient.I.Y==0,"threshold 150 is still short range");
 b.CastDistance=151;Check(CombatWorld.TryMobileSmartGroundCast(42,151,false,false,false,south)&&NetClient.I.Y==151,"above threshold goes to far point");
 b.CastDistance=100;Monster(5,190);Check(CombatWorld.TryMobileSmartGroundCast(10413,100,false,false,false,south)&&NetClient.I.X==100&&NetClient.I.Y==0,"short range still prefers a monster within range+radius");
 CombatWorld.I.monsters.Clear();b.CastDistance=0;Check(CombatWorld.TryMobileSmartGroundCast(42,float.PositiveInfinity,false,false,false,south)&&NetClient.I.Y==400,"unbounded distance uses a finite far point");
 b.CastDistance=300;b.TargetEnemy=false;Monster(6,350);Check(CombatWorld.TryMobileSmartGroundCast(42,300,false,false,false,east)&&NetClient.I.X==300&&NetClient.I.Y==0,"non-enemy ground ignores monsters and goes to far point");Unchanged("ground fallback");
 Check(CombatWorld.TryMobileSmartGroundCast(42,300,false,false,false,new Vector2(1000,1000))&&NetClient.I.X*NetClient.I.X+NetClient.I.Y*NetClient.I.Y<=90000,"diagonal far point stays inside range after rounding");
 // 5. Single target tips, no auto-walk.
 Clean();AuthoritativeProfessionSkill.Enabled=true;selected=Monster(2,150);TargetSelect.CurrentSourceForIndependentRuntime=selected;
 Check(!CombatWorld.TryMobileSmartUnitCast(42,100)&&NetClient.I.Uses==0&&UITip.Last==CombatWorld.MobileTargetTooFarTip,"selected target out of range tips 目标太远");Unchanged("too far");
 TargetSelect.CurrentSourceForIndependentRuntime=null;Check(!CombatWorld.TryMobileSmartUnitCast(42,100)&&UITip.Last==CombatWorld.MobileNoTargetTip,"no target in range tips 附近没有目标");
 TargetSelect.CurrentSourceForIndependentRuntime=selected;Monster(3,60);Check(CombatWorld.TryMobileSmartUnitCast(42,100)&&NetClient.I.LastId==3&&UITip.Shows==2,"out-of-range selection still casts on an in-range nearest");
 selected.hp=0;CombatWorld.I.monsters.Remove(3);Check(!CombatWorld.TryMobileSmartUnitCast(42,100)&&UITip.Last==CombatWorld.MobileNoTargetTip,"dead selection is not 'too far'");Unchanged("single tips");
 // 7. Heal with a monster selected casts on self, matching desktop TryFriendlyOrSelf.
 Clean();AuthoritativeProfessionSkill.Enabled=true;b=AuthoritativeProfessionSkill.Value;b.TargetEnemy=false;b.TargetSelf=true;b.SelfFallback=true;b.TargetTeam=true;
 Player(10,50);TargetSelect.CurrentSourceForIndependentRuntime=Monster(1,20);
 Check(CombatWorld.TryMobileSmartUnitCast(10301,100)&&NetClient.I.LastId==0&&NetClient.I.Uses==1,"heal with monster selected casts on self, not nearest teammate");
 b.SelfFallback=false;Check(CombatWorld.TryMobileSmartUnitCast(10301,100)&&NetClient.I.LastId==10,"without advertised self fallback the existing target search is kept");
 b.SelfFallback=true;CharData.hp=0;Check(!CombatWorld.TryMobileSmartUnitCast(10301,100)||NetClient.I.LastId!=0,"dead caster never self-casts");CharData.hp=100;
 Clean();Win05.Info.canEnemy=0;Win05.Info.canFriendly=1;TargetSelect.CurrentSourceForIndependentRuntime=Monster(1,20);Check(CombatWorld.TryMobileSmartUnitCast(10102,100)&&NetClient.I.LastId==0,"legacy friendly with monster selected casts on self");
 Clean();AuthoritativeProfessionSkill.Enabled=true;TargetSelect.CurrentSourceForIndependentRuntime=Monster(1,20);Check(CombatWorld.TryMobileSmartUnitCast(42,100)&&NetClient.I.LastId==1,"enemy skill still hits the selected monster");Unchanged("heal self");
 Console.WriteLine("PASS mobile cast production logic: "+checks+" checks (stubbed Unity/network boundaries; no device execution)");return 0;
 }
}
