namespace CrossSort;

// 按角色保存开箱、分解和补货目标。每个不可逆动作只允许一个物品 ID。
public sealed record LoopAccess
{
    internal const int EquippedSlots=12;
    public int MateriaLimit {get;set;}=EquippedSlots;
    public uint CofferId {get;set;}
    public uint CofferJob {get;set;}
    public uint DesynthId {get;set;}
    public int DesynthMinLevel {get;set;}=1;
    public int DesynthMaxLevel {get;set;}=9999;
    public bool DesynthCommonOnly {get;set;}
    public bool DesynthProtectRecommended {get;set;}
    public int CofferLimit {get;set;}=1;
    public int DesynthLimit {get;set;}=1;
    public string Kit {get;set;}="";
    public int RestockFreeSlots {get;set;}

    internal static bool ValidRange(int min,int max)=>min>=1 && max>=min && max<=9999;
    internal bool CanOpen(uint job)=>job!=0 && (CofferJob==0 || CofferJob==job);
    internal bool CanDesynth(uint level,int rarity)=>ValidRange(DesynthMinLevel,DesynthMaxLevel) &&
        level>=DesynthMinLevel && level<=DesynthMaxLevel && (!DesynthCommonOnly || rarity==1);
    internal bool CanExtract(int completedSlots)=>MateriaLimit is >=1 and <=EquippedSlots &&
        System.Numerics.BitOperations.PopCount((uint)completedSlots)<MateriaLimit;
}
