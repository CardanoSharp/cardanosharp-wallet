using System.Formats.Cbor;

namespace CardanoSharp.Wallet.Cbor
{
    public interface ICborCodec<T>
    {
        T Read(CborReader reader);
        void Write(CborWriter writer, T value);
    }
}
