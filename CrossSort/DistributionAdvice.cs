using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private void BoardAdvice(Distribution d)
    {
        if(!d.Ready)
        {
            Hint("请先补齐库存或解决预览提示。");
            if(Button("查看整理预览"))Navigate(0);
            return;
        }
        var scope=PreviewScope();
        if(quickMode)
        {
            if(Button("切换到全面整理试算")){sortChoice.Select(false,settings.QuickByDefault);dirty=true;return;}
        }
        if(!settings.TransitOnly && deposits.Count>0)
        {
            if(Button("查看本次入库"))OpenDepositList();
            Flow("有单次入库指令，暂不改变分配策略。");ImGui.TextDisabled("有单次入库指令，暂不改变分配策略。");
        }
        if(d.Inactive.Length!=0)
        {
            ImGui.TextColored(Gold,"已设置的仓库未参与");
            foreach(int i in d.Inactive)
            {
                ImGui.PushID(i);
                if(ImGui.SmallButton("调整去向"))
                {ImGui.PopID();OpenAdvancedRoutes();boardQuery=settings.GroupName(i);return;}
                Same();ImGui.TextWrapped(settings.GroupName(i)+"  →  "+SpaceLabel(settings.PrimaryOf(i))+"    "+DistributionText(d,i));
                ImGui.PopID();
            }
            ImGui.Separator();
        }
        if(d.Outside.Count!=0 && ImGui.CollapsingHeader($"另放 {d.Outside.Values.Sum()} 格  ·  {d.Outside.Count} 组有物品在指定仓以外"))
        {
            foreach(var (group,n) in d.Outside.OrderByDescending(p=>p.Value))
            {
                ImGui.PushID("outside"+group);
                if(ImGui.SmallButton("调整备用仓"))ImGui.OpenPopup("extras");
                Same();ImGui.TextWrapped($"{settings.GroupName(group)}    首选 {SpaceLabel(settings.PrimaryOf(group))}    另放 {n} 格");
                if(ImGui.BeginPopup("extras")){DestinationMenu(group);ImGui.EndPopup();}
                ImGui.PopID();
                if(dirty)return;
            }
        }
        ImGui.TextColored(Gold,"可以释放的空间");
        var candidates=analysis.Where(r=>r.Potential>0).ToArray();
        int saved=0;
        if(candidates.Length>0)
        {
            mergeTrial??=MergePlanner.Build(scope,candidates.ToDictionary(r=>new MergeKey(r.Id,r.Hq),_=>mergeDefault),
                settings,supplyTree,deposits.Keys,Name);
            if(mergeTrial.Merge is {} merged)
            {
                saved=merged.Savings.Values.Sum();
                if(saved>0)
                {
                    if(Button("查看合堆")){activityPage=0;valuePage=compareSpacePlan=false;spaceFilter="";Navigate(SpacePage);return;}
                    Same();ImGui.TextWrapped($"单独合并同品质物品预计省 {saved} 格。与全面整理的收益可能重复。");
                }
            }
        }
        RefreshGear(scope);
        int cabinet=gearRows.Count(r=>!r.Advice.Box && r.Advice.Storable>0 && !settings.GearProtected(r.Advice.Id) &&
            r.Advice.Uses.Any(u=>u.Cabinet!=null && KnownCabinet(u)==false));
        if(cabinet>0)
        {
            if(Button("查看收藏柜")){hideStored=true;Navigate(CabinetPage);return;}
            Same();ImGui.TextWrapped($"按收录记录，有 {cabinet} 种装备可进一步核对耐久和保护状态。");
        }
        if(saved==0 && cabinet==0)ImGui.TextDisabled("目前没有可确认的合堆或收藏建议。");
        if(!settings.TransitOnly)
        {
            var need=settings.Targets.Keys.Concat(settings.Rules.Keys.Where(id=>Info(id).Category is 44 or 46))
                .Distinct().Where(LowStock).ToArray();
            if(need.Length!=0)
            {
                if(Button("检查备料")){LookUp(need[0]);return;}
                Same();ImGui.TextWrapped($"成品不足 {need.Length} 种    "+string.Join("、",need.Take(4).Select(Name)));
            }
        }
        ImGui.Separator();
        ImGui.TextColored(Gold,"同类分散    "+d.Split.Length+" 组");
        if(d.Split.Length==0){ImGui.TextDisabled("没有需要集中到同一仓库的细分类。");return;}
        ImGui.TextWrapped("仅比较参与的雇员和鸟包。集中会改变其他物品的去向，试算不改规则。");
        bool busy=routeTrial is {IsCompleted:false};
        foreach(int id in d.Split)
        {
            ImGui.PushID(id);
            bool chosen=trialGroup==id;
            string target=chosen?trialTarget:d.Best(id);
            bool allow=!quickMode && (settings.TransitOnly || deposits.Count==0 && delivered.Count==0);
            if(allow)
            {
                ImGui.BeginDisabled(busy);
                if(Button(chosen?"收起":"试算集中",chosen))
                {
                    trialGroup=chosen?0:id;trialTarget=target;
                    routeTrial=chosen || target==""?null:StartRouteTrial(scope,id,target);
                }
                ImGui.EndDisabled();Same();
            }
            ImGui.AlignTextToFramePadding();Text(settings.GroupName(id));
            string amounts=DistributionText(d,id);
            Flow(amounts);ImGui.PushStyleColor(ImGuiCol.Text,Aqua);ImGui.TextWrapped(amounts);ImGui.PopStyleColor();
            if(allow && trialGroup==id)DrawRouteTrial(scope,id,d);
            ImGui.PopID();
            if(dirty || section!=1)return;
        }
    }

    private Task<RouteTrial> StartRouteTrial(List<Store> scope,int id,string target)
    {
        // Resolve live sheets on the game thread. Worker receives a detached
        // ruleset and the same immutable snapshots used by the confirmation.
        var opts=SortingPresets.Copy(settings);
        var snapshot=plan;
        var facts=scope.SelectMany(s=>s.Slots.OfType<Stack>()).Select(x=>x.Id).Distinct().ToDictionary(i=>i,Info);
        var recipes=opts.TransitOnly || opts.Targets.Count==0?null:Recipes;
        return Task.Run(()=>RouteTrial.Compare(scope,opts,snapshot,id,target,facts,recipes));
    }
    private void DrawRouteTrial(List<Store> scope,int id,Distribution d)
    {
        ImGui.Indent(16*Scale);
        try
        {
            ImGui.AlignTextToFramePadding();Text("优先留位");Same();ImGui.SetNextItemWidth(169*Scale);
            ImGui.BeginDisabled(routeTrial is {IsCompleted:false});
            if(ImGui.BeginCombo("##for",trialTarget==""?"选择仓库":SpaceLabel(trialTarget)))
            {
                foreach(var s in scope.Where(s=>s.Key!="bag" && !settings.Avoids(id,s.Key) && (!settings.Strict.Contains(s.Key) || settings.Assigned(id,s.Key))))
                    if(ImGui.Selectable(SpaceLabel(s.Key)+"###"+s.Key,trialTarget==s.Key))
                    {trialTarget=s.Key;routeTrial=StartRouteTrial(scope,id,s.Key);}
                ImGui.EndCombo();
            }
            ImGui.EndDisabled();
            if(routeTrial==null){Hint("目前没有可用的首选仓库。");return;}
            if(!routeTrial.IsCompleted){Same();Hint("正在核对格位和雇员往返…");return;}
            if(routeTrial.IsFaulted)
            {
                ImGui.TextWrapped("无法验证可执行路线，保留原方案。"+routeTrial.Exception?.GetBaseException().Message);
                return;
            }
            var r=routeTrial.Result;
            if(!ReferenceEquals(r.Source,plan) || dirty || !d.Ready || r.Group!=id || r.Target!=trialTarget)return;
            if(r.Problem!=""){ImGui.TextWrapped(r.Problem);return;}
            ImGui.TextWrapped($"占用 {r.StoresBefore} → {r.StoresAfter} 仓    {SpaceLabel(r.Target)} {r.Before} → {r.After} 格    另有 {r.OtherMoved} 格其他物品换仓或变更数量");
            ImGui.TextWrapped($"打开雇员 {r.VisitsBefore} → {r.VisitsAfter} 次    移动 {r.StepsBefore} → {r.StepsAfter} 步    背包占用 {r.BagDelta:+0;-0;0} 格    鸟包 {r.BirdDelta:+0;-0;0} 格");
            ImGui.TextWrapped("应用后长期优先为本组留位。可右键分组取消，开始整理前不会移动物品。");
            if(Button("应用去向并更新预览"))
            {
                RouteTrial.Prefer(settings,id,r.Target);
                Change();ChangeBoardTab(0);Navigate(0);routeTrial=null;trialGroup=0;
            }
        }
        finally{ImGui.Unindent(16*Scale);}
    }
}
