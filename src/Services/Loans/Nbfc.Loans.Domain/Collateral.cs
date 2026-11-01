using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Loans.Domain;

public enum GoldPledgeStatus { Proposed, Valued, Pledged, Released }
public enum GoldItemType { Chain, Ring, Bangle, Necklace, Earring, Coin, Other }

public sealed class GoldPledge : Entity
{
    private readonly List<GoldItem> _items = [];

    private GoldPledge() { }

    public Guid ApplicationId { get; private set; }
    public string? PacketNumber { get; private set; }
    public GoldPledgeStatus Status { get; private set; } = GoldPledgeStatus.Proposed;
    public decimal TotalGrossWeightGrams { get; private set; }
    public decimal TotalNetWeightGrams { get; private set; }
    public decimal? RatePerGram22K { get; private set; }
    public decimal? ValuationAmount { get; private set; }
    public Guid? ValuedBy { get; private set; }
    public DateTimeOffset? ValuedAt { get; private set; }
    public DateTimeOffset? PledgedAt { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }
    public string? BranchCode { get; private set; }
    public IReadOnlyList<GoldItem> Items => _items;

    internal static GoldPledge Propose(Guid applicationId) => new() { ApplicationId = applicationId };

    /// <summary>Value = net weight × 22K rate × (purity / 22). LTV is checked by Credit against this amount.</summary>
    internal void Value(IEnumerable<GoldItem> items, decimal ratePerGram22K, string packetNumber, string branchCode, Guid officerId, DateTimeOffset now)
    {
        if (Status is GoldPledgeStatus.Pledged or GoldPledgeStatus.Released)
            throw new DomainException("gold.locked", "Gold already pledged or released.");
        var list = items.ToList();
        if (list.Count == 0) throw new DomainException("gold.no_items", "At least one gold item is required.");
        if (ratePerGram22K <= 0) throw new DomainException("gold.rate", "Gold rate must be positive.");

        _items.Clear();
        foreach (var item in list)
        {
            item.AttachTo(Id, ratePerGram22K);
            _items.Add(item);
        }

        TotalGrossWeightGrams = _items.Sum(i => i.GrossWeightGrams);
        TotalNetWeightGrams = _items.Sum(i => i.NetWeightGrams);
        RatePerGram22K = ratePerGram22K;
        ValuationAmount = Math.Round(_items.Sum(i => i.ItemValue), 2);
        PacketNumber = packetNumber;
        BranchCode = branchCode;
        ValuedBy = officerId;
        ValuedAt = now;
        Status = GoldPledgeStatus.Valued;
    }

    public void Pledge(DateTimeOffset now)
    {
        Status = GoldPledgeStatus.Pledged;
        PledgedAt = now;
    }

    public void Release(DateTimeOffset now)
    {
        if (Status == GoldPledgeStatus.Released) return;
        Status = GoldPledgeStatus.Released;
        ReleasedAt = now;
    }
}

public sealed class GoldItem : Entity
{
    private GoldItem() { }

    public Guid PledgeId { get; private set; }
    public GoldItemType ItemType { get; private set; }
    public int Quantity { get; private set; }
    public decimal GrossWeightGrams { get; private set; }
    public decimal NetWeightGrams { get; private set; }
    public decimal PurityKarat { get; private set; }
    public decimal ItemValue { get; private set; }

    public static GoldItem Create(GoldItemType type, int quantity, decimal grossWeight, decimal netWeight, decimal purityKarat)
    {
        if (quantity <= 0) throw new DomainException("gold.quantity", "Quantity must be positive.");
        if (netWeight <= 0 || netWeight > grossWeight) throw new DomainException("gold.weight", "Net weight must be positive and not exceed gross weight.");
        if (purityKarat is < 18 or > 24) throw new DomainException("gold.purity", "Only 18K–24K gold is accepted.");
        return new GoldItem { ItemType = type, Quantity = quantity, GrossWeightGrams = grossWeight, NetWeightGrams = netWeight, PurityKarat = purityKarat };
    }

    internal void AttachTo(Guid pledgeId, decimal ratePerGram22K)
    {
        PledgeId = pledgeId;
        ItemValue = Math.Round(NetWeightGrams * ratePerGram22K * PurityKarat / 22m, 2);
    }
}
