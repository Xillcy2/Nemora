namespace Nemora.Communities;

[Flags]
public enum Origin { Unknown=1, Synthetic=2, PlayerOutcome=4, External=8 }
public enum Result { Accepted, Invalid, Restricted, OutOfOrder, Full, Unknown, Insufficient, Early, Duplicate }
public enum Goods { Food, Prosthesis }
public enum Policy { Military, Communal, Religious, Trading, Decentralized }
public readonly record struct Entry(long Sequence, Origin Origin);
public readonly record struct Stock(long Food=0,long Prostheses=0,long Coins=0,long People=0)
{
    internal const long Limit=1_000_000_000_000;
    internal bool Valid => Food is >=0 and <=Limit && Prostheses is >=0 and <=Limit &&
        Coins is >=0 and <=Limit && People is >=0 and <=Limit;
    public static Stock operator +(Stock a,Stock b)=>checked(new(a.Food+b.Food,a.Prostheses+b.Prostheses,
        a.Coins+b.Coins,a.People+b.People));
    public static Stock operator -(Stock a,Stock b)=>checked(new(a.Food-b.Food,a.Prostheses-b.Prostheses,
        a.Coins-b.Coins,a.People-b.People));
}

public readonly record struct Ledger(Stock Opening,Stock Produced,Stock Used,Stock Inbound,Stock Outbound,Stock Reserved)
{
    public Stock Owned=>Opening+Produced+Inbound-Used-Outbound;
    public Stock Available=>Owned-Reserved;
    public long Unfed=>Math.Max(0,Available.People-Available.Food);
    public long Surplus=>Math.Max(0,Available.Food-Available.People);
    public static Ledger operator +(Ledger a,Ledger b)=>new(a.Opening+b.Opening,a.Produced+b.Produced,
        a.Used+b.Used,a.Inbound+b.Inbound,a.Outbound+b.Outbound,a.Reserved+b.Reserved);
}

public readonly record struct Shipment(long Id,ulong Seller,ulong Buyer,Goods Goods,long Quantity,
    long Price,long Departed,long Arrival,long Deadline)
{
    public Stock Cargo=>Goods==Goods.Food ? new(Food:Quantity) : new(Prostheses:Quantity);
    public Stock Payment=>new(Coins:Price);
}

public readonly record struct Period(long Harvest,long Crafted,long Births,long Deaths,long Fittings);
public readonly record struct Report(ulong Faction,Policy Policy,int Towns,Ledger Balance,long LocalFoodGap,
    long MissedMeals,long Delivered,long Defaults,Origin Origin);
public readonly record struct Town(ulong Id,ulong Faction,Ledger Balance,long LastPeriod,long MissedMeals,
    long Delivered,long Defaults,long InternalSales=0,long InternalDefaults=0);

public sealed partial class Region
{
    readonly Dictionary<ulong,Policy> factions=new();
    readonly Dictionary<ulong,Town> towns=new();
    readonly Dictionary<long,Shipment> shipments=new();
    readonly SortedSet<(long Deadline,long Id)> deadlines=new();
    // These commitments reserve headroom as well as stock so settlement cannot overflow.
    readonly Dictionary<ulong,Stock> incoming=new();
    public int Capacity {get;}
    public int TradeCapacity {get;}
    public long Time {get;private set;}
    public long Sequence {get;private set;}
    public long Contracts {get;private set;}
    public int Pending=>shipments.Count;
    public Region(int capacity=1000,int tradeCapacity=4096)
    {
        if(capacity is <=0 or >100000) throw new ArgumentOutOfRangeException(nameof(capacity));
        if(tradeCapacity is <=0 or >100000) throw new ArgumentOutOfRangeException(nameof(tradeCapacity));
        Capacity=capacity;
        TradeCapacity=tradeCapacity;
    }

    public static Origin Combine(params ReadOnlySpan<Origin> inputs)
    {
        Origin result=0;
        foreach(var input in inputs) result|=input==0 ? Origin.Unknown : input;
        return result==0 ? Origin.Unknown : result;
    }
    Result Check(Entry e)=>e.Origin!=Origin.Synthetic ? Result.Restricted :
        e.Sequence<=0 || e.Sequence-1!=Sequence ? Result.OutOfOrder : Result.Accepted;
    public Town? Inspect(ulong id)=>towns.TryGetValue(id,out var t)?t:null;
    public Shipment? Contract(long id)=>shipments.TryGetValue(id,out var s)?s:null;
    public Report? Summarize(ulong faction)
    {
        if(!factions.TryGetValue(faction,out var policy)) return null;
        Ledger sum=default;
        int n=0;
        long gap=0,missed=0,delivered=0,defaults=0;
        foreach(var t in towns.Values)
        {
            if(t.Faction!=faction) continue;
            sum+=t.Balance;
            n++;
            gap+=t.Balance.Unfed;
            missed+=t.MissedMeals;
            // Each internal transaction occurs on both town ledgers. Deduct the seller copy.
            delivered+=t.Delivered-t.InternalSales;
            defaults+=t.Defaults-t.InternalDefaults;
        }
        return new(faction,policy,n,sum,gap,missed,delivered,defaults,Origin.Synthetic);
    }
    public Result Found(Entry e,ulong id,ulong faction,Policy policy,Stock opening)
    {
        var check=Check(e);
        if(check!=Result.Accepted) return check;
        if(id==0 || faction==0 || !Enum.IsDefined(policy) || !opening.Valid ||
            factions.TryGetValue(faction,out var known) && known!=policy) return Result.Invalid;
        if(towns.ContainsKey(id)) return Result.Duplicate;
        if(towns.Count>=Capacity) return Result.Full;
        towns.Add(id,new(id,faction,new(opening,default,default,default,default,default),-1,0,0,0));
        factions[faction]=policy;
        Sequence=e.Sequence;
        return Result.Accepted;
    }

    bool Fits(ulong id,Ledger b,Stock extra=default)
    {
        var expected=incoming.GetValueOrDefault(id)+extra;
        return b.Produced.Valid && b.Used.Valid && b.Inbound.Valid && b.Outbound.Valid &&
            b.Reserved.Valid && b.Owned.Valid && b.Available.Valid && (b.Inbound+expected).Valid &&
            (b.Owned+expected).Valid && (b.Outbound+b.Reserved).Valid;
    }

    // One synthetic accounting period per town per timestamp. Supply and census changes precede meals.
    public Result Settle(Entry e,ulong id,Period p)
    {
        var check=Check(e);
        if(check!=Result.Accepted) return check;
        if(!towns.TryGetValue(id,out var t)) return Result.Unknown;
        if(t.LastPeriod==Time) return Result.Duplicate;
        var production=new Stock(p.Harvest,p.Crafted,0,p.Births);
        if(!production.Valid || p.Deaths<0 || p.Deaths>t.Balance.Available.People ||
            p.Fittings is <0 or >Stock.Limit) return Result.Invalid;
        var b=t.Balance;
        var supply=b.Available+production;
        long people=supply.People-p.Deaths;
        long meals=Math.Min(people,supply.Food);
        if(p.Fittings>supply.Prostheses || p.Fittings>people) return Result.Insufficient;
        var after=b with { Produced=b.Produced+production, Used=b.Used+new Stock(meals,p.Fittings,0,p.Deaths) };
        long missed=t.MissedMeals+people-meals;
        if(!Fits(id,after) || missed>Stock.Limit) return Result.Full;
        towns[id]=t with { Balance=after, LastPeriod=Time, MissedMeals=missed };
        Sequence=e.Sequence;
        return Result.Accepted;
    }

    public Result Migrate(Entry e,ulong from,ulong to,long people)
    {
        var check=Check(e);
        if(check!=Result.Accepted) return check;
        if(from==to || people is <=0 or >Stock.Limit) return Result.Invalid;
        if(!towns.TryGetValue(from,out var a) || !towns.TryGetValue(to,out var b)) return Result.Unknown;
        if(people>a.Balance.Available.People) return Result.Insufficient;
        var delta=new Stock(People:people);
        var left=a.Balance with {Outbound=a.Balance.Outbound+delta};
        var right=b.Balance with {Inbound=b.Balance.Inbound+delta};
        if(!Fits(from,left) || !Fits(to,right)) return Result.Full;
        towns[from]=a with {Balance=left};
        towns[to]=b with {Balance=right};
        Sequence=e.Sequence;
        return Result.Accepted;
    }
}
