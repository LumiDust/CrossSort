using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private ExchangeKitReview? exchangeKitReview;
    private bool ReviewingExchangeKit=>exchangeKitReview!=null;
    private void ResetExchangeKitReview()=>exchangeKitReview=null;

    private bool ExchangeKitAllowed(uint id)=>!sessionLocks.Contains(id) && StockItemExists(id) &&
        liveRules.Exchanges.ForToken(id).Count>0;
    private bool ExchangeKitReady=>opened && section==GalleryPage && GalleryReady && !StockQueryConflict &&
        transferReview==null && !armorReview && kitPreview==null && ipcRequest?.Active!=true;

    private bool OpenExchangeKit(SupplyKit kit,string message)
    {
        ResetExchangeKitReview();
        ShowKits();
        kitIndex=settings.Kits.IndexOf(kit);
        kitNotice=message;
        return InKits;
    }

    private bool DrawExchangeKit(IReadOnlyDictionary<uint,int> targets,ExchangeWallet wallet)
    {
        bool ready=ExchangeKitReady;
        if(exchangeKitReview is {} prior && (!ready || !prior.Matches(settings,character,targets)))
        {
            ResetExchangeKitReview();
            ImGui.TextWrapped("筹备目标、清单或角色状态已变化，请重新核对。");
        }
        if(exchangeKitReview==null)
        {
            var kit=settings.LinkedExchangeKit();
            bool disabled=!ready || targets.Count==0 && kit==null;
            ImGui.BeginDisabled(disabled);
            bool start=Primary(kit==null?"加入物资清单…":"更新物资清单…");
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(!ready?"请返回当前角色并结束其他任务。":disabled?"暂无可加入的代币。":
                    "先核对背包目标总数。仅修改物资清单，不取货、不兑换。");
            if(!start || disabled)return false;
            exchangeKitReview=new(settings,character,targets,ExchangeKitAllowed);
        }

        var review=exchangeKitReview;
        ImGui.TextWrapped($"核对「{review.Name}」 · 背包目标已含日常保留量");
        if(review.Recreate)ImGui.TextWrapped("原关联清单已删除。确认后会新建一份停用的清单。");
        else if(review.Kit==null)ImGui.TextDisabled("新清单默认停用，勾选清单后才参与整理和补货。");
        else if(review.Enabled)ImGui.TextWrapped("这份清单已启用，修改会影响后续整理和补货。");
        if(review.Rows.Any(r=>r.Change==ExchangeKitChange.Remove))
            ImGui.TextWrapped("旧目标默认保留。勾选「移除」只删除对应清单行。");
        if(review.Rows.Length>0)
        {
            float height=Math.Min(8,review.Rows.Length*2+1)*ImGui.GetFrameHeightWithSpacing();
            bool show=Panel("##exchangeKitChanges",0,height);
            try
            {
                if(show)foreach(var row in review.Rows)DrawExchangeKitRow(review,row);
            }
            finally{EndPanel();}
        }
        int remove=review.Rows.Count(r=>r.Change==ExchangeKitChange.Remove && review.Selected.Contains(r.Id));
        ImGui.TextWrapped($"已选 {review.Selected.Count} 项 · 其中移除 {remove} 项。仅保存清单，不取货、不兑换。");
        if(Button("取消##exchangeKit")){ResetExchangeKitReview();return false;}
        if(review.Selected.Count==0 && review.Kit is {} existing)
        {
            Flow("查看清单");
            return Button("查看清单") && OpenExchangeKit(existing,"已定位兑换备料清单，未修改目标。");
        }
        string label=review.Kit==null?"确认新建清单":"确认更新清单";
        Flow(label);
        ImGui.BeginDisabled(review.Selected.Count==0);
        bool confirm=Primary(label);
        ImGui.EndDisabled();
        if(!confirm)return false;
        if(!ExchangeKitReady || review.Apply(settings,player.ContentId,targets,ExchangeKitAllowed,
            id=>wallet.Read(id,0).Bag) is not {} result)
        {
            ResetExchangeKitReview();
            toasts.ShowNormal("清单、目标或补货限制已变化，请重新核对。");
            return false;
        }
        KitChanged();
        return OpenExchangeKit(result,review.Kit==null?"已新建兑换备料清单，勾选后可进行出发试算。":
            $"已更新 {review.Selected.Count} 项，其中移除 {remove} 项。");
    }

    private void DrawExchangeKitRow(ExchangeKitReview review,ExchangeKitRow row)
    {
        ImGui.PushID((int)row.Id);
        try
        {
            bool selected=review.Selected.Contains(row.Id);
            ImGui.BeginDisabled(!row.Editable);
            bool toggle=ImGui.Checkbox("##include",ref selected);
            ImGui.EndDisabled();
            if(toggle && row.Editable)
            {
                if(selected)review.Selected.Add(row.Id);else review.Selected.Remove(row.Id);
            }
            Same();
            if(row.Change!=ExchangeKitChange.Blocked || StockItemExists(row.Id)){StockIcon(row.Id);Text(Name(row.Id));}
            else Text($"物品 #{row.Id}");
            if(ImGui.IsItemHovered())ImGui.SetTooltip($"物品 #{row.Id}"+(row.Baseline is {} n?$" · 上次写入 {n:N0}":""));
            string detail=row.Change switch
            {
                ExchangeKitChange.Add=>$"新增 · {row.Target:N0}",
                ExchangeKitChange.Update=>$"更新 · {row.Before!.Total:N0} → {row.Target:N0}（{row.Target-row.Before.Total:+#,0;-#,0;0}）",
                ExchangeKitChange.Remove=>$"移除 · 原目标 {row.Before!.Total:N0}",
                ExchangeKitChange.Same=>$"不变 · {row.Target:N0}",
                ExchangeKitChange.Edited=>$"手动设置 · 保留 {row.Before!.Total:N0} 件及原品质",
                ExchangeKitChange.Deleted=>"手动删除 · 不恢复",
                _=>"受限或无效 · 跳过"
            };
            Flow(detail);
            if(row.Change==ExchangeKitChange.Remove || row.Change==ExchangeKitChange.Blocked)
                ImGui.TextColored(Amber,detail);
            else if(row.Editable)Hint(detail);
            else ImGui.TextDisabled(detail);
        }
        finally{ImGui.PopID();}
    }
}
