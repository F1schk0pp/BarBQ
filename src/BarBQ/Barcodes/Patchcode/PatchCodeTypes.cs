namespace BarBQ.Barcodes.Patchcode;

[Flags]
public enum PatchCodeTypes : byte
{
    None = 0,
    Patch1 = 1, // WWNN
    Patch2 = 2, // WNNW
    Patch3 = 4, // WNWN
    Patch4 = 8, // NWWN
    Patch6 = 16, // NNWW
    PatchT = 32, // NWNW (transfer patch)
    All = Patch1 | Patch2 | Patch3 | Patch4 | Patch6 | PatchT
}