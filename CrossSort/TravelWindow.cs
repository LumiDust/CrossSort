using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private static readonly string[] TravelLabels=["自动（优先 Lifestream）","Lifestream","游戏原生传送","自行跨图"];
    private void TravelSettings()
    {
        int id=(int)settings.LeveTravel;
        ImGui.SetNextItemWidth(203*Scale);
        if(ImGui.Combo("##travel",ref id,TravelLabels,TravelLabels.Length))
        {settings.LeveTravel=(GearTravel)id;SavePreferences();}
    }

    private void ShowTravelPlan(GearJourney trip)
    {
        if(trip.Hops.Length==0){Hint("本段无需传送。");return;}
        var names=trip.Hops.Select(h=>h.Via==GearTravel.Manual?ZoneLabel(h.To)+"（自行前往）":
            h.Point!.Name+(h.Local?"（城内换乘）":"（"+TravelLabels[(int)h.Via]+"）"));
        ImGui.TextWrapped("跨图路线    "+string.Join(" → ",names));
        var first=trip.Hops.First();
        if(trip.Hops.Any(h=>h.Paid))
        {
            string quote=first.Paid?$"首段报价 {first.Point!.Cost} 金币    ":"";
            ImGui.TextWrapped($"{quote}本次上限 {trip.Limit} 金币，出发前逐段核价。传送券按游戏设置处理。");
            if(!Affordable(trip))ImGui.TextColored(Amber,"首段报价超过上限，请调整预算或自行跨图。");
        }
    }

    private static bool Affordable(GearJourney trip)=>trip.Hops.FirstOrDefault() is not {Paid:true} h ||
        h.Point!.Cost<=trip.Limit;

    private bool SingleTripReview(GearPick pick,GearDestination? destination)
    {
        if(singleTrip==null || !ReferenceEquals(travelPick,pick) || !singleTrip.Current(client.TerritoryType,settings))
        {
            singleInn=destination==null?ChooseInn():null;
            var goal=destination??singleInn?.Clerk;
            singleTrip=PlanTrip(goal==null?[]:[(1,goal)]);
            travelPick=pick;singleTravelConsent=false;
        }
        if(destination==null)ShowInn(singleInn);
        ShowTravelPlan(singleTrip);
        if(!Affordable(singleTrip))return false;
        if(singleTrip.Hops.All(x=>x.Via==GearTravel.Manual))return true;
        ImGui.Checkbox("同意按以上路线和预算自动传送",ref singleTravelConsent);
        return singleTravelConsent;
    }
}
