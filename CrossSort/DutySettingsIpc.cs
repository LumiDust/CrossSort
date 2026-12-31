namespace CrossSort;

internal enum DutySettingsTab { Delivery,Exchange,Coffer,Desynth,Restock,Materia }

// 只接受固定的页面名或空参数，不提交维护任务。
internal static class DutySettingsIpc
{
    internal static string OpenSettings(string? key,bool ready,Action<DutySettingsTab> show)
    {
        DutySettingsTab? tab=key switch
        {
            "delivery"=>DutySettingsTab.Delivery,
            "exchange"=>DutySettingsTab.Exchange,
            "coffer"=>DutySettingsTab.Coffer,
            "desynth"=>DutySettingsTab.Desynth,
            "restock"=>DutySettingsTab.Restock,
            "materia"=>DutySettingsTab.Materia,
            _=>null
        };
        if(!ready || tab==null)return "unavailable";
        show(tab.Value);
        return "opened";
    }

    internal static string ExchangeDefaults(string? input,CompanyPermissions? settings,Func<uint,bool> available)
    {
        if(input!="" || settings is not {ValidExchange:true} || !available(settings.Product))return "";
        return FormattableString.Invariant($"{settings.Product}|{settings.Reserve}|{settings.Limit}");
    }

    internal static string CompanyDefaults(string? input,CompanyProfile? settings,Func<uint,bool> available)
    {
        if(input!="" || settings is not {ValidExchange:true} || !available(settings.Product))return "";
        return FormattableString.Invariant($"{settings.Product}|{settings.Reserve}|{settings.Limit}");
    }
}
