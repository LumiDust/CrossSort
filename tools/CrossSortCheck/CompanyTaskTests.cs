using CrossSort;

internal static class CompanyTaskTests
{
    internal static void Offers(Lumina.GameData sheets,Action<bool,string> test)
    {
        var groups=sheets.GetExcelSheet<Lumina.Excel.Sheets.GCScripShopCategory>()!;
        var stock=sheets.GetSubrowExcelSheet<Lumina.Excel.Sheets.GCScripShopItem>()!;
        var items=sheets.GetExcelSheet<Lumina.Excel.Sheets.Item>()!;
        CompanyOffer[] Read(byte company,int rank,uint? id=null)=>CompanyOfferCatalog.Read(groups,stock,company,rank,id);
        test(CompanyOfferCatalog.Encode(Read(0,11))=="" && Read(1,0).Length==0 &&
            Read(4,11).Length==0 && Read(2,19).Length==0,"未加入军团、阵营或军衔无效时不提供报价");
        for(byte gc=1;gc<=3;gc++)
        {
            var start=Read(gc,1);
            var all=Read(gc,11);
            test(start.Any(x=>x.Id==CompanyExchangeRules.Venture && x.Price==200) &&
                start.All(x=>x.Rank==1) && start.Length<all.Length &&
                !Read(gc,7).Any(x=>x.Id==21800) && Read(gc,8).Any(x=>x.Id==21800 && x.Price==200),
                $"军团 {gc} 的探险币和幻象棱晶价格及军衔门槛");
            test(all.Where(x=>x.Id is >=21069 and <=21071).Single().Id==21068u+gc &&
                all.All(x=>x.Id is >0 and <1000000 && x.Price is >0 and <=100000 &&
                    x.Rank<=11 && items.GetRow(x.Id).EquipSlotCategory.RowId==0 && !items.GetRow(x.Id).IsCollectable) &&
                all.Select(x=>x.Id).Distinct().Count()==all.Length,
                $"军团 {gc} 的商品去重、排除装备收藏品和其他军团传送券");
            test(all.All(x=>Read(gc,11,x.Id).Single()==x),
                $"军团 {gc} 商品目录与逐件重新核价相符");
            var pairs=CompanyOfferCatalog.Encode(all).Split(',');
            test(pairs.Length==all.Length && pairs.Contains("21072:200") && pairs.Contains("4632:1440") &&
                pairs.All(s=>s.Count(c=>c==':')==1 && s.All(c=>char.IsAsciiDigit(c)||c==':')),
                $"军团 {gc} Offers 仅导出商品编号和单价");
        }
    }

    internal static void Run(Action<bool,string> test)
    {
        SettingsIpc(test);
        GeneralCompanyIpc(test);
        DeliveryCleanup(test);
        var prefix=Guid.NewGuid().ToString("N")+"|9001|2|";
        var turn=CompanyTask.Parse(prefix+"0|0|50000|99|70000|10")!;
        var buy=CompanyTask.Parse(prefix+"1|21072|50000|99|70000|10")!;
        test(CompanyExchangeRules.MatchesRank(0,1) && CompanyExchangeRules.MatchesRank(3,4) &&
            !CompanyExchangeRules.MatchesRank(1,1) && !CompanyExchangeRules.MatchesRank(0,0) &&
            !CompanyExchangeRules.MatchesRank(uint.MaxValue,1),"国服探险币首行索引 0 对应军衔 1，拒绝错位或无效军衔");
        bool Same(uint item=34818,int bag=1,int slot=5,int seals=36882,int free=57,uint reward=1809)=>
            CompanyTask.SameDelivery(34818,1,5,36882,57,1809,item,bag,slot,seals,free,reward);
        test(Same() && !Same(item:34819) && !Same(bag:4) && !Same(slot:6),"隐藏筹备列表时仍须匹配同一件主背包装备和格位");
        test(!Same(seals:36881) && !Same(free:58) && !Same(reward:1810),"交装确认拒绝余额、空格或报酬发生变化");
        test(CompanyTask.CanResumeDelivery(1,2,2,false) && !CompanyTask.CanResumeDelivery(0,2,2,false) &&
            !CompanyTask.CanResumeDelivery(1,1,2,false) && !CompanyTask.CanResumeDelivery(1,2,1,false) &&
            !CompanyTask.CanResumeDelivery(1,2,2,true),"交装后仅在已到账、报酬页关闭、稀有品页仅背包时重新绑定列表");
        test(!(turn with {Slots=58}).NeedsDelivery(new(){DeliveryLimit=1},1,58) &&
            !(turn with {Slots=140}).NeedsDelivery(new(){DeliveryLimit=1},1,58),"筹备列表重建后保留已交件数，不再选第二件");
        var access=new CompanyPermissions();
        test(!turn.Allowed(null,9001,2) && !buy.Allowed(null,9001,2),"角色未设置目标时不交易");
        test(!turn.Allowed(access,9001,2) && !buy.Allowed(access,9001,2),"未列出装备或商品时不交易");
        access.DeliveryIds.Add(123);
        test(turn.Allowed(access,9001,2) && !turn.Allowed(access,9002,2) && !turn.Allowed(access,9001,3)
            && !buy.Allowed(access,9001,2),"仅允许本角色、本军团、指定动作");
        test(!(turn with {Slots=0}).Allowed(access,9001,2),"未指定背包阈值时不交纳");
        access.Product=42;
        test(!buy.Allowed(access,9001,2),"不接受与角色设置不符的商品");
        access.Product=21072;
        test(buy.Allowed(access,9001,2) && !buy.Allowed(access,9002,2) && !buy.Allowed(access,9001,3),
            "仅接受当前角色和军团的指定商品");
        access.Limit=0;
        test(!buy.Allowed(access,9001,2),"单笔上限无效时不兑换");
        access.Limit=20;
        access.Reserve=71000;
        test(!buy.Allowed(access,9001,2),"保留值冲突时不执行");
        test(CompanyTask.Parse("x")==null && CompanyTask.Parse(prefix+"2|0|0|0|0|0")==null &&
            CompanyTask.Parse(prefix+"1|21072|-1|99|70000|10")==null &&
            CompanyTask.Parse(prefix+"1|21072|0|100|70000|10")==null,"拒绝无效参数");
        bool Safe(uint item=123,int bag=1,int slot=0,int qty=1,bool protect=false,bool modified=false,int seals=1000,uint level=600)
            =>CompanyTask.CanDeliver(access.Delivery,item,level,bag,slot,qty,protect,modified,2000,seals,90000);
        test(Safe() && !Safe(124) && !Safe(bag:4) && !Safe(slot:35) && !Safe(qty:2) && !Safe(protect:true) &&
            !Safe(modified:true) && !Safe(seals:87999),"交装检查容器、槽位、改造、保留规则、数量与军票容量");
        test(access.DeliveryLimit==140 && turn.NeedsDelivery(access,0,0) && turn.NeedsDelivery(access,9,9) &&
            !turn.NeedsDelivery(access,10,10) && !buy.NeedsDelivery(access,0,0),"交装默认沿用空格阈值，与兑换请求隔离");
        access.DeliveryLimit=1;
        test(turn.NeedsDelivery(access,0,9) && !turn.NeedsDelivery(access,1,9) && !turn.NeedsDelivery(access,0,10),
            "仅交一件时，确认一件或达到空格阈值就停止，即使 V1 兑换数量为 99");
        access.DeliveryMinLevel=590;
        access.DeliveryMaxLevel=600;
        test(!Safe(level:589) && Safe(level:590) && Safe(level:600) && !Safe(level:601),
            "交装品级包含上下界，越界即跳过");
        access.DeliveryExcluded.Add(123);
        test(!turn.Allowed(access,9001,2) && !Safe(),"排除清单优先于白名单，全部排除时不发起交装");
        access.DeliveryIds.Add(124);
        test(turn.Allowed(access,9001,2) && !Safe() && Safe(124) && !Safe(124,bag:3200) && !Safe(124,protect:true),
            "加入其他装备不会解除排除、兵装库或套装保护");
        var saved=System.Text.Json.JsonSerializer.Serialize(access);
        var reloaded=System.Text.Json.JsonSerializer.Deserialize<CompanyPermissions>(saved)!;
        test(!reloaded.Listed(123) && reloaded.DeliveryTarget(124,590) && !reloaded.DeliveryTarget(124,589) &&
            !turn.NeedsDelivery(reloaded,1,1),"按角色保存交装上限、品级、排除清单和白名单");
        access.DeliveryMinLevel=601;
        test(!turn.Allowed(access,9001,2) && !Safe(124),"交装品级倒置时拒绝请求");
        access.DeliveryMinLevel=1;
        access.DeliveryLimit=0;
        test(!turn.Allowed(access,9001,2) && !Safe(124),"交装上限为零时拒绝请求");
        access.DeliveryLimit=141;
        test(!turn.Allowed(access,9001,2) && !Safe(124),"交装上限超出主背包容量时拒绝请求");
    }

    private static void DeliveryCleanup(Action<bool,string> test)
    {
        static DeliveryExit Exit(bool supply=false,bool reward=false,bool menu=false,
            bool ready=false,bool leaving=false,bool idle=true)=>
            CompanyTask.ExitDelivery(supply,reward,menu,ready,leaving,idle);
        test(Exit(supply:true)==DeliveryExit.Wait && Exit(menu:true)==DeliveryExit.Wait &&
            Exit(menu:true,ready:true)==DeliveryExit.CloseMenu && Exit(menu:true,ready:true,leaving:true)==DeliveryExit.Wait,
            "筹备列表和人事对话依次关闭，等待菜单就绪且不重复发送退出");
        test(Exit(reward:true)==DeliveryExit.UnexpectedReward && Exit(reward:true,leaving:true)==DeliveryExit.UnexpectedReward &&
            Exit(idle:false)==DeliveryExit.Wait && Exit(leaving:true,idle:false)==DeliveryExit.Wait &&
            Exit()==DeliveryExit.Done && Exit(leaving:true)==DeliveryExit.Done,
            "意外报酬页不能视为交装结束，仅窗口关闭且角色空闲后完成");
    }

    private static void GeneralCompanyIpc(Action<bool,string> test)
    {
        const string prefix="fedcba9876543210fedcba9876543210|9001|2|";
        const string delivery=prefix+"0|0|0|1|0|10|";
        const string purchase=prefix+"1|21072|50000|3|70000|0|1|1|9999|";
        var turn=CompanyTask.ParseGeneral(delivery+"1|548|600|34815,34820")!;
        var buy=CompanyTask.ParseGeneral(purchase)!;
        var profile=new CompanyProfile{Product=21072,Reserve=30000,Limit=2};
        test(DutySettingsIpc.CompanyDefaults("",profile,id=>id==21072)=="21072|30000|2" &&
            DutySettingsIpc.CompanyDefaults("9001",profile,_=>true)=="" &&
            DutySettingsIpc.CompanyDefaults("",null,_=>true)=="" &&
            DutySettingsIpc.CompanyDefaults("",profile,_=>false)=="",
            "通用兑换参数仅提供本角色有效且在售的独立设置");
        profile.Threshold=30000;
        test(DutySettingsIpc.CompanyDefaults("",profile,_=>true)=="","独立兑换设置无效时不导出参数");
        var legacy=new CompanyPermissions{DeliveryIds=[34815],DeliveryExcluded=[34818],Product=21072,Reserve=60000,Limit=1};
        test(turn.IsGeneral && turn.Allowed(null,9001,2) && !turn.Allowed(null,9002,2) &&
            !turn.Allowed(null,9001,1),"通用交装不需本地配置，但绑定角色和军团");
        var rules=turn.Delivery(legacy);
        test(!rules.Target(34815,548) && !rules.Target(34820,600) && rules.Target(34818,548) &&
            rules.Target(34818,600) && !rules.Target(34818,547) && !rules.Target(34818,601),
            "通用交装使用本次黑名单和品级上下限，不读旧配置的白名单或排除清单");
        bool Safe(uint id=34818,int bag=1,int qty=1,bool protect=false,bool modified=false,int seals=1000)=>
            CompanyTask.CanDeliver(rules,id,548,bag,2,qty,protect,modified,1809,seals,90000);
        test(Safe() && !Safe(34815) && !Safe(bag:4) && !Safe(qty:2) && !Safe(protect:true) &&
            !Safe(modified:true) && !Safe(seals:89000),"黑名单模式仍限制主背包、件数、装备保护和军票容量");
        test(turn.NeedsDelivery(null,0,9) && !turn.NeedsDelivery(null,1,9) && !turn.NeedsDelivery(null,0,10) &&
            !buy.NeedsDelivery(null,0,0),"本次交装达到数量或空格目标即停，兑换不会触发交装");
        test(CompanyTask.ParseGeneral(delivery+"140|1|9999|")!.Delivery(null).Target(34815,548),
            "空黑名单允许符合条件的装备");
        test(buy.Allowed(null,9001,2) && !buy.Allowed(null,9002,2) && !buy.Allowed(null,9001,3) &&
            buy.ExchangeTerms(legacy)==(50000,3),"通用兑换只执行当前角色和军团的本次参数");
        var old=CompanyTask.Parse(prefix+"1|21072|50000|3|70000|0")!;
        var oldDelivery=CompanyTask.Parse(prefix+"0|0|0|1|0|10")!;
        test(!CompanyTask.Eligible(rules,34815,548,1,2,1,false,false) &&
            !CompanyTask.Eligible(rules,34818,547,1,2,1,false,false) &&
            !CompanyTask.Eligible(rules,34818,548,1,2,1,true,false) &&
            turn.CanFinishDelivery(0,true) && turn.CompletionNotice(0).Contains("0 件"),
            "合法扫描后仅有黑名单、品级不符或受保护装备时关闭交装并如实报告 0 件");
        var between=CompanyTask.ParseGeneral(prefix+"0|0|0|1|0|51|140|1|9999|")!;
        test(between.NeedsDelivery(null,0,38) && !CompanyTask.RewardFits(1582,89869,90000) &&
            !CompanyTask.RewardFits(1809,89869,90000) && between.CanFinishDelivery(0,true),
            "剩余 131 军票容量且没有能交的装备时，通用交装允许关窗收尾");
        test(!CompanyTask.RewardFits(1809,90000,90000) && !CompanyTask.RewardFits(1809,87287,90000) &&
            CompanyTask.RewardFits(1809,87286,90000) && CompanyTask.RewardFits(248,89000,90000),
            "军票已满或不够加成时跳过该件，仍可选择容得下的低报酬装备");
        test(CompanyTask.ValidSeals(90000,90000) && !CompanyTask.ValidSeals(90001,90000) &&
            !CompanyTask.ValidSeals(0,0) && !CompanyTask.ValidSeals(-1,90000) && !CompanyTask.ValidSeals(0,100001) &&
            CompanyTask.ValidReward(1582) && !CompanyTask.ValidReward(0) && !CompanyTask.ValidReward(10001),
            "合法满额可以收尾，超上限余额、未知容量和异常筹备报酬必须拒绝");
        test(between.CompletionNotice(0,true).Contains("军票容量不足") &&
            between.CompletionNotice(0,true).Contains("0 件") && between.CanFinishDelivery(4,true) &&
            between.CompletionNotice(4,true).Contains("4 件") && between.CompletionNotice(4,true).Contains("军票容量不足"),
            "军票容量不足时保留实交件数，与没有符合条件的装备区分");
        test(CompanyTask.Eligible(rules,34818,548,1,2,1,false,false) &&
            !CompanyTask.RewardFits(1809,89000,90000) && !turn.CanFinishDelivery(0,false) &&
            !oldDelivery.CanFinishDelivery(0,true) && !buy.CanFinishDelivery(0,true) &&
            oldDelivery.CanFinishDelivery(1,true) && turn.CanFinishDelivery(1,false) && turn.CompletionNotice(1).Contains("1 件"),
            "未完成扫描、旧协议首次无候选或兑换请求均不能作为空交装成功");
        test(!old.IsGeneral && old.ExchangeTerms(legacy)==(60000,1) && !old.Allowed(null,9001,2) &&
            CompanyTask.Parse(purchase)==null && CompanyTask.ParseGeneral(prefix+"0|0|0|1|0|10")==null,
            "新旧军团协议不可混用，旧版兑换仍取更严格限制");
        test(CompanyTask.ParseGeneral(delivery+"1|1|9999|"+string.Join(',',Enumerable.Range(1,512)))!=null &&
            CompanyTask.ParseGeneral(delivery+"1|1|9999|"+string.Join(',',Enumerable.Range(1,513)))==null,
            "通用黑名单最多 512 项，超限拒绝整次请求");
        string[] invalid=["1|1|9999","0|1|9999|","141|1|9999|","1|0|9999|","1|2|1|","1|1|10000|",
            "1|1|9999|0","1|1|9999|1000000","1|1|9999|1,","1|1|9999|,2","1|1|9999|2,2",
            "1|1|9999|1,x","1|1|9999|1, 2","1|1|9999|+1","1|1|9999|1|2"];
        test(invalid.All(s=>CompanyTask.ParseGeneral(delivery+s)==null) &&
            CompanyTask.ParseGeneral(prefix+"0|0|0|1|0|0|1|1|9999|")==null,
            "黑名单或交装参数损坏时整次拒绝，不能丢弃某项继续交装");
        test(CompanyTask.ParseGeneral(purchase+"1")==null && CompanyTask.ParseGeneral(purchase.Replace("21072","0"))==null &&
            CompanyTask.ParseGeneral(purchase.Replace("70000","50000"))==null &&
            CompanyTask.ParseGeneral(purchase.Replace("70000|0","70000|10"))==null &&
            CompanyTask.ParseGeneral(purchase.Replace("9999","9998"))==null &&
            CompanyTask.ParseGeneral(purchase.Replace("|3|","|100|"))==null,
            "通用兑换禁止无效商品、阈值、数量或混入交装参数");
    }

    private static void SettingsIpc(Action<bool,string> test)
    {
        List<DutySettingsTab> shown=[];
        foreach(var tab in Enum.GetValues<DutySettingsTab>())
        {
            shown.Clear();
            string key=tab.ToString().ToLowerInvariant();
            test(DutySettingsIpc.OpenSettings(key,true,shown.Add)=="opened" && shown.SequenceEqual([tab]),
                $"duty settings opens only requested tab {key}");
        }
        shown.Clear();
        string?[] invalid=[null,"","Delivery","exchange ","exchange|123","0","unknown"];
        test(invalid.All(key=>DutySettingsIpc.OpenSettings(key,true,shown.Add)=="unavailable") &&
            DutySettingsIpc.OpenSettings("delivery",false,shown.Add)=="unavailable" && shown.Count==0,
            "duty settings rejects invalid keys, extra arguments and unavailable UI without navigation");

        var config=new CompanyPermissions{Product=21072,Reserve=50000,Limit=20,DeliveryIds=[123]};
        var before=System.Text.Json.JsonSerializer.Serialize(config);
        test(DutySettingsIpc.ExchangeDefaults("",config,id=>id==21072)=="21072|50000|20" &&
            before==System.Text.Json.JsonSerializer.Serialize(config),
            "exchange defaults returns just three decimal fields without editing settings");
        test(DutySettingsIpc.ExchangeDefaults("",config,_=>false)=="" &&
            DutySettingsIpc.ExchangeDefaults("",null,_=>true)=="",
            "exchange defaults requires current role settings and a verified company offer");
        int calls=0;
        string Read(string? input="")=>DutySettingsIpc.ExchangeDefaults(input,config,_=>{calls++;return true;});
        test(Read(null)=="" && Read("123")=="" && Read(" ")=="" && calls==0,
            "exchange defaults rejects caller-supplied character, empty null and whitespace");
        config.Product=0;
        test(Read()=="","exchange defaults does not infer a missing product");
        config.Product=1000000;
        test(Read()=="","exchange defaults rejects non-base product ids");
        config.Product=21072;
        config.Reserve=-1;
        test(Read()=="","exchange defaults rejects negative reserve");
        config.Reserve=100000;
        test(Read()=="","exchange defaults rejects excessive reserve");
        config.Reserve=0;
        config.Limit=0;
        test(Read()=="","exchange defaults rejects zero limit");
        config.Limit=100;
        test(Read()=="" && calls==0,"invalid exchange settings never reach the shop lookup");
        config.Limit=1;
        test(Read()=="21072|0|1" && calls==1,"exchange defaults preserves zero reserve and single-item limit");
    }
}
