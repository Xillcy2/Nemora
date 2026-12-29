namespace Nemora.Communities;

public sealed partial class Region
{
    // Price is the total for the entire cargo. Both sides retain ownership until delivery.
    public Result Reserve(Entry e,ulong seller,ulong buyer,Goods goods,long quantity,long price,long arrival,long deadline)
    {
        var check=Check(e);
        if(check!=Result.Accepted) return check;
        if(seller==buyer || !Enum.IsDefined(goods) || quantity is <=0 or >Stock.Limit ||
            price is <=0 or >Stock.Limit || arrival<=Time || deadline<=arrival) return Result.Invalid;
        if(!towns.TryGetValue(seller,out var a) || !towns.TryGetValue(buyer,out var b)) return Result.Unknown;
        if(Pending>=TradeCapacity || Contracts>=Stock.Limit) return Result.Full;
        var s=new Shipment(e.Sequence,seller,buyer,goods,quantity,price,Time,arrival,deadline);
        var left=a.Balance with {Reserved=a.Balance.Reserved+s.Cargo};
        var right=b.Balance with {Reserved=b.Balance.Reserved+s.Payment};
        if(!left.Available.Valid || !right.Available.Valid) return Result.Insufficient;
        if(!Fits(seller,left,s.Payment) || !Fits(buyer,right,s.Cargo)) return Result.Full;
        towns[seller]=a with {Balance=left};
        towns[buyer]=b with {Balance=right};
        Index(s);
        Contracts++;
        Sequence=e.Sequence;
        return Result.Accepted;
    }

    void Index(Shipment s)
    {
        shipments.Add(s.Id,s);
        deadlines.Add((s.Deadline,s.Id));
        incoming[s.Seller]=incoming.GetValueOrDefault(s.Seller)+s.Payment;
        incoming[s.Buyer]=incoming.GetValueOrDefault(s.Buyer)+s.Cargo;
    }

    public Result Resolve(Entry e,long contract,bool delivered)
    {
        var check=Check(e);
        if(check!=Result.Accepted) return check;
        if(!shipments.TryGetValue(contract,out var s)) return Result.Unknown;
        if(delivered && Time<s.Arrival) return Result.Early;
        Close(s,delivered);
        Sequence=e.Sequence;
        return Result.Accepted;
    }

    void Close(Shipment s,bool delivered)
    {
        bool local=towns[s.Seller].Faction==towns[s.Buyer].Faction;
        void Release(ulong id,Stock owed,Stock expected)
        {
            var town=towns[id];
            var b=town.Balance;
            b=b with {Reserved=b.Reserved-owed};
            if(delivered) b=b with {Outbound=b.Outbound+owed,Inbound=b.Inbound+expected};
            towns[id]=town with {Balance=b,Delivered=town.Delivered+(delivered?1:0),
                Defaults=town.Defaults+(delivered?0:1),
                InternalSales=town.InternalSales+(local && id==s.Seller && delivered?1:0),
                InternalDefaults=town.InternalDefaults+(local && id==s.Seller && !delivered?1:0)};
            incoming[id]-=expected;
        }
        Release(s.Seller,s.Cargo,s.Payment);
        Release(s.Buyer,s.Payment,s.Cargo);
        deadlines.Remove((s.Deadline,s.Id));
        shipments.Remove(s.Id);
    }

    public int Advance(long time)
    {
        if(time<Time) throw new ArgumentOutOfRangeException(nameof(time));
        Time=time;
        int expired=0;
        while(deadlines.Count>0 && deadlines.Min.Deadline<=Time)
        {
            Close(shipments[deadlines.Min.Id],false);
            expired++;
        }
        return expired;
    }
}
