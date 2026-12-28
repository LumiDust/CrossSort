using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace CrossSort;

internal sealed record RuleIdea(string Target,int Group=0,string Name="",string[]? Sources=null,
    string Contains="",string Without="",string Quality="",bool Supplement=false,string Reason="");

// Both local phrases and the model must go through the same bounded set of
// operations. Never deserialize a provider response into an Options object.
internal sealed class AdviceContext
{
    internal sealed record Choice(string Title,string Detail,string Reason,int Group,ClassRule? Rule,string Key)
    {
        internal bool Selected=true;
        internal string Target=Key;
        internal bool Edited;
        internal int Hits,Protected;
        internal readonly Dictionary<string,int> Conflicts=[];
        internal void Retain(string reason)
        {
            Protected++;
            Conflicts[reason]=Conflicts.GetValueOrDefault(reason)+1;
        }
        internal void Move(string key){Target=key;Selected=Edited=true;}
    }
    private sealed record Response(RuleIdea[] Suggestions);
    private static readonly JsonSerializerOptions Json=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=8,AllowDuplicateProperties=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly Dictionary<string,Action<ClassRule>> Sources=BuildSources();
    private static Dictionary<string,Action<ClassRule>> BuildSources()
    {
        var map=new Dictionary<string,Action<ClassRule>>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in ClassSource.Roots.SelectMany(x=>x.Nodes()).GroupBy(x=>x.Name).Where(g=>g.Count()==1))
        {
            var node=group.Single();
            map[node.Name]=rule=>node.Select(rule,true);
        }
        map["染料"]=map["染剂"]=map["成品染剂"]=r=>r.Dyes=true;
        map["绝武"]=r=>r.Ultimate=true;
        map["幻化武器"]=r=>r.Glamour=true;
        map["商城衣服"]=map["商城服装候选"]=r=>r.Shop=true;
        map["装备箱"]=r=>r.Subs.Add(Groups.GearBoxSub);
        map["鱼王"]=r=>r.Subs.Add(181);
        map["鱼皇"]=r=>r.Subs.Add(182);
        map["肝武"]=r=>r.Branches.Add(RelicWeapons.Originals);
        foreach(var (id,label) in RelicWeapons.Series)
        {
            string alias=label.Split(' ','（')[0];
            map[alias]=r=>r.Subs.Add(id);
            map[alias+"复制品"]=r=>r.Subs.Add(id+RelicWeapons.CopyOffset);
        }
        return map;
    }
    private static readonly Dictionary<string,int> Aliases=new()
    {
        ["魔晶石"]=20,["鱼王和鱼皇"]=15,["战斗料理"]=17,["家具"]=8,["宝图"]=21,
        ["木材和纺织"]=5,["矿石和金属"]=1,["制作素材"]=103
    };
    private readonly Dictionary<string,string> stores=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string> aliases=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int,string> groups=[];
    private readonly Options baseline;
    private readonly string original;
    private readonly List<Store> scope;
    private readonly HashSet<int> pinned;
    internal readonly List<Choice> Choices=[];
    internal readonly List<string> Skipped=[];
    internal readonly string Prompt;
    internal IEnumerable<string> Targets=>stores.Values;
    internal bool Automatic=>Prompt=="";
    internal AdviceContext(Options saved,List<Store> scope,ShelfProposal draft,string prompt,string[] roster)
    {
        this.scope=scope;
        original=JsonSerializer.Serialize(saved);
        baseline=SortingPresets.Copy(saved);
        draft.ManualEdits(baseline);
        pinned=draft.Picks.Keys.ToHashSet();
        Prompt=prompt.Trim();
        for(int i=0;i<roster.Length;i++)
        {
            var s=scope.FirstOrDefault(x=>x.Key==roster[i]);
            if(s==null)continue;
            var code="R"+(i+1);
            stores[code]=s.Key;
            foreach(var label in new[]{code,s.Name,"雇员"+(i+1),"雇员"+(char)('A'+i),(i+1)+"号雇员"})
                if(label!="")aliases[label]=code;
        }
        if(scope.Any(s=>s.Key=="bird"))
        {
            stores["bird"]="bird";
            foreach(var label in new[]{"鸟包","陆行鸟鞍囊","鞍囊","bird"})aliases[label]="bird";
        }
        if(!saved.TransitOnly && Prompt.Contains("背包"))
        {stores["bag"]="bag";aliases["背包"]="bag";}
        foreach(int id in baseline.Priority)
            if(baseline.Active(id) && !Protected(id))groups[id]=baseline.GroupName(id);
    }

    private bool Protected(int id)=>pinned.Contains(id) || pinned.Contains(baseline.RouteOwner(id)) ||
        baseline.ManualRoute(id) || baseline.AvoidStores.ContainsKey(baseline.RouteOwner(id));

    internal string Payload(IEnumerable<Store> known)
    {
        // Only the player-authored instruction, preset labels, anonymous
        // warehouse codes and aggregate slot counts leave the plugin.
        string text=Prompt;
        foreach(var s in known.Where(s=>s.Key is not ("bag" or "bird")).OrderByDescending(s=>s.Name.Length))
        {
            var code=stores.FirstOrDefault(p=>p.Value==s.Key).Key??"未参与仓库";
            if(s.Name!="")text=text.Replace(s.Name,code,StringComparison.OrdinalIgnoreCase);
            if(s.Key.Length>5)text=text.Replace(s.Key,code,StringComparison.Ordinal);
        }
        var stock=scope.Where(s=>stores.ContainsValue(s.Key) || s.Key=="bag" && !baseline.TransitOnly).Select(s=>
        {
            var code=stores.FirstOrDefault(p=>p.Value==s.Key).Key;
            return new{code=code??"bag",canTarget=code!=null,capacity=s.Slots.Length,used=s.Slots.Count(x=>x!=null),
                strict=baseline.Strict.Contains(s.Key),
                slots=s.Slots.OfType<Stack>().Where(x=>!x.Locked)
                    .GroupBy(x=>ShelfLayout.Section(baseline,x.Group)).Where(g=>groups.ContainsKey(g.Key))
                    .ToDictionary(g=>g.Key,g=>g.Count())};
        }).ToArray();
        var used=stock.SelectMany(x=>x.slots.Keys).ToHashSet();
        var available=groups.Where(p=>p.Key<1000 && InitialGroups.Known(p.Key) &&
                (p.Key<=158 || used.Contains(p.Key) || Prompt.Contains(p.Value)) ||
                p.Key>=1000 && Prompt.Contains(p.Value) && text.Contains(p.Value))
            .ToDictionary(p=>p.Key,p=>p.Key>=1000?p.Value:InitialGroups.Nodes[p.Key].Name);
        return JsonSerializer.Serialize(new{prompt=text,stores=stock,groups=available,
            sources=Sources.Keys.Where(x=>!Automatic || x is "成品染剂" or "绝武" or "幻化武器" or "装备箱" or "鱼王" or "古武" or "魂武")},Json);
    }

    internal string Review(AdvisorClient.Answer answer)
    {
        if(answer.Error=="" && Parse(answer.Text))return "AI 已返回建议，以下去向和容量由本地核对。";
        string issue=answer.Error!=""?answer.Error:"模型返回的格式无法识别。";
        if(Automatic)return issue+" 点击「返回本地草案」可继续离线分析。";
        Local();
        return issue+" 已尝试本地解析。";
    }

    internal bool Parse(string text)
    {
        Choices.Clear();Skipped.Clear();
        if(text.Length>24000)return false;
        text=text.Trim();
        int n=text.IndexOf('\n');
        if(text.StartsWith("```") && text.EndsWith("```") && n>=0 && n<text.Length-4)
            text=text[(n+1)..^3];
        try
        {
            var response=JsonSerializer.Deserialize<Response>(text,Json);
            if(response?.Suggestions is not {Length:<=12} ideas || ideas.Any(i=>i==null))return false;
            foreach(var idea in ideas)Validate(idea);
            return true;
        }
        catch(JsonException){return false;}
    }
    private static bool Safe(string? text,int max)=>text!=null && text.Length<=max &&
        !text.Any(char.IsControl) && !text.Contains("##") && !text.Contains("://");
    private void Validate(RuleIdea idea)
    {
        if(!Safe(idea.Target,32) || !Safe(idea.Name,36) || !Safe(idea.Reason,110) ||
           !Safe(idea.Contains,48) || !Safe(idea.Without,48) || idea.Quality is not ("" or "HQ" or "NQ"))
        {Skipped.Add("建议包含无效文本或品质。");return;}
        if(!stores.TryGetValue(idea.Target,out var key))
        {Skipped.Add("目标仓库不存在或未参与整理。");return;}
        if(idea.Group!=0)
        {
            int id=idea.Group;
            if(!baseline.Classes.ContainsKey(id) || id>=1000 && !Prompt.Contains(baseline.GroupName(id)) ||
               idea.Sources?.Length>0 || idea.Supplement ||
               idea.Contains!="" || idea.Without!="" || idea.Name!="" || idea.Quality!="")
            {Skipped.Add("调整去向只能指定已有分类和仓库。");return;}
            string name=baseline.GroupName(id);
            if(!groups.ContainsKey(id))
            {
                int owner=baseline.RouteOwner(id);
                string why=!baseline.Active(id)?"分类或上级已停用":
                    pinned.Contains(id) || pinned.Contains(owner)?"保留本次手动调整":
                    baseline.AvoidStores.ContainsKey(owner)?"保留仓库排除规则":
                    owner!=id?$"沿用上级「{baseline.GroupName(owner)}」的手动去向":"保留手动指定的去向";
                Skipped.Add(name+" · "+why);return;
            }
            if(baseline.PrimaryOf(id)==key || Choices.Any(x=>x.Group==id))
            {Skipped.Add(name+" · 已有相同去向或清单中重复。");return;}
            Choices.Add(new(name,"调整分类去向",idea.Reason,id,null,key));return;
        }
        var sources=idea.Sources??[];
        var title=idea.Name.Trim();
        if(title=="" || sources.Length>12 || sources.Length==0 && string.IsNullOrWhiteSpace(idea.Contains) ||
           sources.Any(x=>string.IsNullOrWhiteSpace(x) || !Sources.ContainsKey(x)) ||
           idea.Supplement && key=="bag" || baseline.Classes.Count+Choices.Count>=InitialGroups.Nodes.Count+512)
        {Skipped.Add("新组缺少有效来源、名称或超过数量限制。");return;}
        if(baseline.Priority.Any(i=>baseline.GroupName(i)==title) || Choices.Any(x=>x.Title==title))
        {Skipped.Add(title+" · 保留同名分类。");return;}
        var rule=new ClassRule{Name=title,Preset=false,All=sources.Length==0,RespectManual=true,
            Contains=idea.Contains.Trim(),Without=idea.Without.Trim(),AfterPreset=idea.Supplement,
            Grade=idea.Quality=="HQ"?1:idea.Quality=="NQ"?2:0};
        foreach(string s in sources)Sources[s](rule);
        string detail=(rule.AfterPreset?"新建补位组":"新建组")+" · "+string.Join("、",sources)+
            (rule.Contains!=""?" 包含「"+rule.Contains+"」":"")+(rule.Without!=""?" 排除「"+rule.Without+"」":"")+" "+idea.Quality;
        Choices.Add(new(title,detail.Trim(),idea.Reason,0,rule,key));
    }

    // A deliberately small offline grammar. Reject an unrecognised phrase
    // instead of guessing the intended scope or accepting only half a clause.
    internal void Local()
    {
        Choices.Clear();Skipped.Clear();
        string[] parts=Regex.Split(Prompt,@"[；;。\r\n]+|[，,](?=\s*(?:把|将|让|新建))")
            .Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray();
        if(parts.Length>12){Skipped.Add("请每次最多输入 12 条要求。");return;}
        foreach(string part in parts)
        {
            string line=Regex.Replace(part,@"\s+","");
            var m=Regex.Match(line,@"^(?:把|将|让)?(?<what>.+?)(?:优先|尽量)?(?:集中放到|集中放在|集中到|集中在|存入|放到|放入|放在|存到|归到|分到|放|→|->)(?<where>.+)$");
            if(!m.Success || !aliases.ContainsKey(m.Groups["where"].Value))
                m=Regex.Match(line,@"^(?<where>.+?)(?:用来|优先)?(?:收纳|存放|放|收)(?<what>.+)$");
            if(!m.Success || !aliases.TryGetValue(m.Groups["where"].Value,out var target))
            {Skipped.Add("未识别去向 · "+part.Trim());continue;}
            string what=m.Groups["what"].Value;
            string title="";
            var named=Regex.Match(what,@"^新建[「“](?<name>[^」”]+)[」”](?:组|分组)?[：:]?(?<source>.+)$");
            if(named.Success){title=named.Groups["name"].Value;what=named.Groups["source"].Value;}
            bool supplement=what.EndsWith("满后",StringComparison.Ordinal);
            if(supplement)what=what[..^2];
            string grade=what.StartsWith("HQ") || what.StartsWith("NQ")?what[..2]:"";
            what=what[grade.Length..];
            var found=baseline.Priority.Where(i=>baseline.GroupName(i)==what).ToArray();
            int group=found.Length==1?found[0]:Aliases.GetValueOrDefault(what);
            if(group!=0 && grade=="" && !supplement && title=="")
            {Validate(new(target,group,Reason:"按输入要求调整"));continue;}
            string keyword=what.StartsWith("名称包含")?what[4..].Trim('「','」','“','”','"'):"";
            string[] sources=keyword!=""?[]:Sources.ContainsKey(what)?[what]:Regex.Split(what,"、|与|和|及|，|,|加上|[+＋]");
            string label=grade+(keyword!=""?keyword:what)+(supplement?"补位":"");
            if(found.Length>0)label+="专项";
            Validate(new(target,Name:title!=""?title:label,Sources:sources,Contains:keyword,Quality:grade,
                Supplement:supplement,Reason:"按输入要求建立分类"));
        }
    }

    internal void KeepEdits(AdviceContext? prior)
    {
        if(prior==null || prior.Prompt!=Prompt)return;
        foreach(var choice in Choices)
        {
            var old=prior.Choices.FirstOrDefault(c=>c.Group==choice.Group && c.Title==choice.Title && c.Detail==choice.Detail);
            if(old==null)continue;
            if(old.Edited && Targets.Contains(old.Target))choice.Move(old.Target);
            choice.Selected=old.Selected && old.Target==choice.Target;
        }
    }

    private (Choice Choice,string Target,bool Edited)[] Selection()=>Choices.Where(c=>c.Selected)
        .Select(c=>(c,c.Target,c.Edited)).ToArray();
    internal sealed record Preview(Options Rules,ShelfAnalysis Report,(Choice Choice,string Target,bool Edited)[] Selected);
    internal bool Apply(Options saved,Preview result)
    {
        if(!result.Report.Forecast || result.Selected.Length==0 || !Selection().SequenceEqual(result.Selected) ||
            original!=JsonSerializer.Serialize(saved))return false;
        SortingPresets.Apply(saved,result.Rules,false);
        return true;
    }
    internal Preview Calculate(Func<List<Store>,Options,Plan> allocate,Func<uint,ItemFacts> facts)
    {
        var rules=SortingPresets.Copy(baseline);
        var ids=new Dictionary<int,Choice>();
        foreach(var choice in Choices)
        {
            choice.Hits=choice.Protected=0;choice.Conflicts.Clear();
            if(!choice.Selected)continue;
            int id=choice.Group;
            if(choice.Rule is {} rule)
            {
                id=rules.AddClass(rule,choice.Target);
                // Existing custom categories keep their relative precedence.
                rules.Priority.Remove(id);rules.Priority.Add(id);rules.OrderTree();
            }
            else
            {
                bool follow=rules.RecommendedRoutes.GetValueOrDefault(id,rules.Classes[id].FollowParent);
                rules.AssignDepot(id,choice.Target);
                if(Automatic && !choice.Edited)rules.RecommendedRoutes[id]=follow;
            }
            ids[id]=choice;
        }
        rules.PendingLayout=false;
        string Conflict(Stack item,int actual)
        {
            if(item.Locked)return "格位受保护";
            if(rules.NoBag.Contains(item.Id))return "不放入背包";
            if(rules.HomeFor(item.Id)!=null)return "单品指定仓库";
            if(rules.ItemGroups.ContainsKey(item.Id))return "单品指定分类";
            if(rules.Rules.ContainsKey(item.Id))return "背包常用规则";
            if(rules.Handy.Contains(item.Id))return "满仓优先留身边";
            if(rules.AvoidStores.ContainsKey(rules.RouteOwner(actual)))return "仓库排除规则";
            if(rules.ManualRoute(actual))return "手动去向 · "+rules.GroupName(actual);
            return actual==0?"其他保留规则":"优先匹配 · "+rules.GroupName(actual);
        }
        Stack? Reclassify(Stack? x,bool active)
        {
            if(x==null)return null;
            var f=facts(x.Id);
            int id=rules.Classify(f,x.Hq);
            if(active)
            {
                int owner=rules.RouteOwner(id);
                foreach(var (group,c) in ids)
                {
                    if(group==owner)
                    {
                        if(x.Locked || rules.HomeFor(x.Id)!=null)c.Retain(Conflict(x,id));
                        else c.Hits++;
                    }
                    else if(c.Rule is {} filter && filter.Matches(f,x.Hq,false))
                    {
                        if(filter.AfterPreset && !x.Locked && rules.SupplementGroups(x with{Group=id},f).Contains(group))
                            c.Hits++;
                        else c.Retain(Conflict(x,id));
                    }
                }
            }
            return x with{Group=id};
        }
        var input=scope.Select(s=>s with{Slots=s.Slots.Select(x=>Reclassify(x,s.Key!="bag" || !rules.TransitOnly)).ToArray()}).ToList();
        return new(rules,new ShelfAnalysis(rules,allocate(input,rules),input,true,facts),Selection());
    }
}
