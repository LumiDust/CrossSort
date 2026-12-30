namespace CrossSort;

// 只保存在当前角色的副本授权中。每个不可逆动作只允许一个物品 ID。
public sealed record LoopAccess
{
    public bool AllowMateria {get;set;}
    public bool AllowCoffer {get;set;}
    public bool AllowDesynth {get;set;}
    public bool AllowRestock {get;set;}
    public uint CofferId {get;set;}
    public uint DesynthId {get;set;}
    public int CofferLimit {get;set;}=1;
    public int DesynthLimit {get;set;}=1;
    public string Kit {get;set;}="";
}
