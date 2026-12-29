using System.Security.Cryptography;
using System.Text.Json;

namespace Nemora.Communities;

public readonly record struct Audit(Ledger Total,long Delivered,long Defaulted,int Pending,long MissedMeals);

public sealed partial class Region
{
    sealed record Settlement(Town Town,Policy Policy);
    sealed record Snapshot(int Capacity,int TradeCapacity,long Sequence,long Time,long Contracts,
        Origin Origin,Settlement[] Towns,Shipment[] Trades);
    static readonly JsonSerializerOptions Json=new() { IgnoreReadOnlyProperties=true };
    const int MaxBytes=128*1024*1024;

    public Audit Verify()
    {
        var held=new Dictionary<ulong,Stock>();
        var expected=new Dictionary<ulong,Stock>();
        foreach(var s in shipments.Values)
        {
            if(s.Id<=2 || s.Id>Sequence || s.Seller==s.Buyer || !towns.ContainsKey(s.Seller) ||
                !towns.ContainsKey(s.Buyer) || !Enum.IsDefined(s.Goods) || s.Quantity is <=0 or >Stock.Limit ||
                s.Price is <=0 or >Stock.Limit || s.Departed<0 || s.Departed>Time || s.Arrival<=s.Departed ||
                s.Deadline<=s.Arrival || s.Deadline<=Time || !deadlines.Contains((s.Deadline,s.Id)))
                throw new InvalidDataException();
            held[s.Seller]=held.GetValueOrDefault(s.Seller)+s.Cargo;
            held[s.Buyer]=held.GetValueOrDefault(s.Buyer)+s.Payment;
            expected[s.Seller]=expected.GetValueOrDefault(s.Seller)+s.Payment;
            expected[s.Buyer]=expected.GetValueOrDefault(s.Buyer)+s.Cargo;
        }
        Ledger total=default;
        long missed=0,completed=0,failed=0,localSales=0,localDefaults=0;
        foreach(var t in towns.Values)
        {
            var b=t.Balance;
            if(t.Id==0 || t.Faction==0 || !factions.ContainsKey(t.Faction) || !b.Opening.Valid ||
                !b.Produced.Valid || !b.Used.Valid || !b.Inbound.Valid || !b.Outbound.Valid ||
                b.Used.Coins!=0 || b.Produced.Coins!=0 || t.LastPeriod< -1 || t.LastPeriod>Time ||
                t.MissedMeals is <0 or >Stock.Limit || t.Delivered is <0 or >Stock.Limit ||
                t.Defaults is <0 or >Stock.Limit ||
                t.Delivered>Contracts || t.Defaults>Contracts-t.Delivered ||
                t.InternalSales<0 || t.InternalSales>t.Delivered || t.InternalDefaults<0 || t.InternalDefaults>t.Defaults || t.LastPeriod==-1 &&
                    (b.Produced!=default || b.Used!=default || t.MissedMeals!=0) ||
                b.Reserved!=held.GetValueOrDefault(t.Id) || incoming.GetValueOrDefault(t.Id)!=expected.GetValueOrDefault(t.Id)
                || !Fits(t.Id,b)) throw new InvalidDataException();
            total+=b;
            missed+=t.MissedMeals;
            completed+=t.Delivered;
            failed+=t.Defaults;
            localSales+=t.InternalSales;
            localDefaults+=t.InternalDefaults;
        }
        if(total.Inbound!=total.Outbound || completed%2!=0 || failed%2!=0 ||
            localSales>completed/2 || localDefaults>failed/2 || Contracts!=completed/2+failed/2+Pending || Contracts>Sequence-towns.Count ||
            Pending!=deadlines.Count || Contracts>Stock.Limit)
            throw new InvalidDataException();
        return new(total,completed/2,failed/2,Pending,missed);
    }

    public byte[] Save()
    {
        Verify();
        using var buffer=new MemoryStream((int)Math.Min(32L<<20,256L+towns.Count*544L+shipments.Count*160L));
        buffer.Position=36;
        JsonSerializer.Serialize(buffer,new Snapshot(Capacity,TradeCapacity,Sequence,Time,
            Contracts,Origin.Synthetic,towns.Values.OrderBy(t=>t.Id).Select(t=>new Settlement(t,factions[t.Faction])).ToArray(),
            shipments.Values.OrderBy(s=>s.Id).ToArray()),Json);
        var data=buffer.ToArray();
        if(data.Length>MaxBytes+36) throw new InvalidDataException();
        "COM1"u8.CopyTo(data);
        SHA256.HashData(data.AsSpan(36),data.AsSpan(4,32));
        return data;
    }

    public static Region Load(ReadOnlySpan<byte> bytes,int capacity,int tradeCapacity=4096)
    {
        if(bytes.Length is <38 or >MaxBytes+36 || !bytes.StartsWith("COM1"u8) ||
            !SHA256.HashData(bytes[36..]).AsSpan().SequenceEqual(bytes[4..36])) throw new InvalidDataException();
        Snapshot s;
        try { s=JsonSerializer.Deserialize<Snapshot>(bytes[36..],Json) ?? throw new InvalidDataException(); }
        catch(JsonException ex) { throw new InvalidDataException("Invalid settlement checkpoint",ex); }
        if(s.Origin!=Origin.Synthetic || s.Time<0 || s.Sequence<0 || s.Contracts<0 ||
            s.Capacity is <=0 or >100000 || s.Capacity>capacity ||
            s.TradeCapacity is <=0 or >100000 || s.TradeCapacity>tradeCapacity ||
            s.Towns==null || s.Towns.Length>s.Capacity || s.Trades==null || s.Trades.Length>s.TradeCapacity)
            throw new InvalidDataException();
        var region=new Region(s.Capacity,s.TradeCapacity) { Sequence=s.Sequence,Time=s.Time,Contracts=s.Contracts };
        foreach(var row in s.Towns)
        {
            if(row==null || !Enum.IsDefined(row.Policy) || !region.towns.TryAdd(row.Town.Id,row.Town) ||
                region.factions.TryGetValue(row.Town.Faction,out var policy) && row.Policy!=policy)
                throw new InvalidDataException();
            region.factions[row.Town.Faction]=row.Policy;
        }
        foreach(var trade in s.Trades)
        {
            if(region.shipments.ContainsKey(trade.Id) || trade.Price is <=0 or >Stock.Limit ||
                trade.Quantity is <=0 or >Stock.Limit) throw new InvalidDataException();
            region.Index(trade);
        }
        if(!region.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException();
        return region;
    }
}
