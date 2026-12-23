using CardanoSharp.Wallet.Cbor;
using Ledger = CardanoSharp.Wallet.Models.Ledger;
﻿using CardanoSharp.Wallet.Models.Transactions;
using PeterO.Cbor2;
using System;

namespace CardanoSharp.Wallet.Extensions.Models.Transactions
{
    public static class AuxiliaryDataExtensions
    {
        public static CBORObject GetCBOR(this AuxiliaryData auxiliaryData)
        {
            return CBORObject.NewArray()
                .Add(auxiliaryData.Metadata)
                .Add(auxiliaryData.List);
        }

        public static AuxiliaryData GetAuxiliaryData(this CBORObject auxiliaryDataCbor)
        {
            //validation
            if (auxiliaryDataCbor == null)
            {
                throw new ArgumentNullException(nameof(auxiliaryDataCbor));
            }
            if (auxiliaryDataCbor.Type != CBORType.Array)
            {
                throw new ArgumentException("auxiliaryDataCbor is not expected type CBORType.Array");
            }

            //get data
            var auxiliaryData = new AuxiliaryData();
            var metadata = auxiliaryDataCbor[0];
            if (metadata != null && metadata.Keys.Count > 0)
            {
                foreach (var key in metadata.Keys)
                {
                    var intKey = key.DecodeValueToInt32();
                    auxiliaryData.Metadata[intKey] = metadata[key].DecodeValueByCborType();
                }
            }
            var list = auxiliaryDataCbor[1];
            if (list != null && list.Count > 0)
            {
                foreach (var item in list.Values)
                {
                    auxiliaryData.List.Add(item.DecodeValueByCborType());
                }
            }

            //return
            return auxiliaryData;
        }

        public static byte[] Serialize(this AuxiliaryData auxiliaryData)
        {
            return auxiliaryData.GetCBOR().EncodeToBytes();
        }

        [System.Obsolete("Use Models.Ledger.AuxiliaryData.FromBytes(bytes).")]
        public static KeepRaw<Ledger.AuxiliaryData> DeserializeAuxiliaryData(this byte[] bytes) =>
            Ledger.AuxiliaryData.FromBytes(bytes);

        [System.Obsolete("Use ToBytes() on the imported value.")]
        public static byte[] Serialize(this KeepRaw<Ledger.AuxiliaryData> value) => value.ToBytes();
    }
}
