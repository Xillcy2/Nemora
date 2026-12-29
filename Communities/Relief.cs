namespace Nemora.Communities;

public readonly record struct Offer(ulong Seller,ulong Buyer,long Food,long Price,Origin Origin);

public sealed partial class Region
{
    // A dry run for one faction. Incoming supplies can reduce expected need but cannot be spent.
    public Result PlanRelief(ulong faction,long unitPrice,Origin origin,out Offer[] offers)
    {
        offers=[];
        if(origin!=Origin.Synthetic) return Result.Restricted;
        if(unitPrice is <=0 or >Stock.Limit) return Result.Invalid;
        if(!factions.ContainsKey(faction)) return Result.Unknown;
        Stock Receivable(Town t)
        {
            var b=t.Balance;
            var due=incoming.GetValueOrDefault(t.Id);
            return new(Food:Stock.Limit-Math.Max(b.Owned.Food,b.Inbound.Food)-due.Food,
                Coins:Stock.Limit-Math.Max(b.Owned.Coins,b.Inbound.Coins)-due.Coins);
        }
        long Supply(Town t)=>Math.Min(t.Balance.Surplus,Math.Min(Receivable(t).Coins/unitPrice,
            Stock.Limit-t.Balance.Outbound.Food-t.Balance.Reserved.Food));
        var local=towns.Values.Where(t=>t.Faction==faction).ToArray();
        var sources=local.Where(t=>Supply(t)>0)
            .OrderByDescending(Supply).ThenBy(t=>t.Id).ToArray();
        var destinations=local.Select(t=>(Town:t,Gap:t.Balance.Unfed-incoming.GetValueOrDefault(t.Id).Food))
            .Where(d=>d.Gap>0).OrderByDescending(d=>d.Gap).ThenBy(d=>d.Town.Id);
        var plan=new List<Offer>();
        int index=0;
        long remaining=0;
        foreach(var (town,gap) in destinations)
        {
            long budget=Math.Min(town.Balance.Available.Coins,
                Stock.Limit-town.Balance.Outbound.Coins-town.Balance.Reserved.Coins);
            long need=Math.Min(Math.Min(gap,Receivable(town).Food),budget/unitPrice);
            while(need>0 && index<sources.Length && plan.Count<TradeCapacity-Pending && plan.Count<Stock.Limit-Contracts)
            {
                var source=sources[index];
                if(remaining==0) remaining=Supply(source);
                long count=Math.Min(remaining,need);
                plan.Add(new(source.Id,town.Id,count,count*unitPrice,Origin.Synthetic));
                need-=count;
                remaining-=count;
                if(remaining==0) index++;
            }
        }
        offers=plan.ToArray();
        return Result.Accepted;
    }
}
