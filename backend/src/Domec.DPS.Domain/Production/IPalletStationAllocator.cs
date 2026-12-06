namespace Domec.DPS.Domain.Production;

public interface IPalletStationAllocator
{
    PalletStation? EvaluateAndReserve(
        PalletRoute route,
        BarcodeLabel label,
        IReadOnlyList<PalletStation> stations,
        IReadOnlyList<BarcodeLabel> inFlight,
        Func<PalletStation, bool> canEnter);

    PalletStation? SelectTarget(
        PalletRoute route,
        BarcodeLabel label,
        IReadOnlyList<PalletStation> stations,
        IReadOnlyList<BarcodeLabel> inFlight,
        Func<PalletStation, bool> canEnter);
}
