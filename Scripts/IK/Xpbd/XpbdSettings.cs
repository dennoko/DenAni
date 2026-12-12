using System;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    /// <summary>XpbdBodySolver の設定。シリアライズできる。</summary>
    [Serializable]
    public sealed class XpbdSettings
    {
        /// <summary>反復回数（既定 20）。</summary>
        [SerializeField] public int Iterations = 20;

        /// <summary>ルート先行の強さ（届かないターゲットの超過分を Hips に先に移す割合。P2-FBIK-05）。</summary>
        [SerializeField] public float RootLead = 0.5f;

        /// <summary>後段で、有効な手足を Two-Bone IK で目標にスナップするか（P2-FBIK-06）。</summary>
        [SerializeField] public bool TwoBoneSnap = true;

        /// <summary>剛性 0.5 のときの姿勢保持のコンプライアンス（剛性 s のとき α = Base × (1 − s) / s）。</summary>
        [SerializeField] public float StiffnessCompliance = 0.02f;

        /// <summary>重み 1 のエフェクタのコンプライアンス（0 で剛）。</summary>
        [SerializeField] public float EffectorCompliance = 0f;

        /// <summary>肘・膝のポールのエフェクタのコンプライアンス（柔らかく引く）。</summary>
        [SerializeField] public float PoleCompliance = 0.01f;

        /// <summary>円錐制限のコンプライアンス。</summary>
        [SerializeField] public float ConeCompliance = 1e-4f;

        /// <summary>体幹・首の関節の、Muscle 0 の姿勢からの最大の曲がり（度）。</summary>
        [SerializeField] public float SpineConeDegrees = 50f;

        /// <summary>肘・膝の最大の曲がり（度）。</summary>
        [SerializeField] public float LimbConeDegrees = 160f;

        /// <summary>曲げ方向の拘束の余裕（上位セグメント長に対する比）。</summary>
        [SerializeField] public float HingeMargin = 0.01f;

        /// <summary>接触を問い合わせ直す間隔（反復回数）。</summary>
        [SerializeField] public int ContactRefreshInterval = 5;

        /// <summary>床平面を使うか（P2-COL-01）。</summary>
        [SerializeField] public bool UseFloor;

        /// <summary>床の高さ。</summary>
        [SerializeField] public float FloorHeight;

        /// <summary>体のカプセルを使うか（P2-COL-03）。</summary>
        [SerializeField] public bool UseBodyCapsules;

        /// <summary>体のカプセルの半径の倍率。</summary>
        [SerializeField] public float CapsuleRadiusScale = 1f;

        /// <summary>体のカプセルの外側のコンプライアンス（減衰の強さ）。</summary>
        [SerializeField] public float CapsuleOuterCompliance = 0.01f;

        /// <summary>複製。</summary>
        public XpbdSettings Clone() => (XpbdSettings)MemberwiseClone();

        /// <summary>剛性からコンプライアンスを求める（剛性 0 以下は拘束なしを表す -1）。</summary>
        public float ComplianceFromStiffness(float stiffness)
        {
            if (stiffness <= 0f) return -1f;
            if (stiffness >= 1f) return 0f;
            return StiffnessCompliance * (1f - stiffness) / stiffness;
        }
    }

    /// <summary>
    /// ドラッグ中の反復回数の自動調整（P2-FBIK-08）。直前の解の所要時間が予算を超えたら反復回数を減らし、余裕があれば戻す。
    /// 確定時は <see cref="XpbdSettings.Iterations"/> で解き直す。
    /// </summary>
    public sealed class XpbdIterationBudget
    {
        public XpbdIterationBudget(int maxIterations = 20, int minIterations = 4, double budgetMilliseconds = 10.0)
        {
            MaxIterations = Math.Max(1, maxIterations);
            MinIterations = Math.Max(1, Math.Min(minIterations, MaxIterations));
            BudgetMilliseconds = budgetMilliseconds;
            Current = MaxIterations;
        }

        public int MaxIterations { get; }
        public int MinIterations { get; }
        public double BudgetMilliseconds { get; set; }

        /// <summary>次の解で使う反復回数。</summary>
        public int Current { get; private set; }

        /// <summary>解の所要時間を報告し、次の反復回数を決める。</summary>
        public int Report(double elapsedMilliseconds)
        {
            if (elapsedMilliseconds > BudgetMilliseconds && Current > MinIterations)
            {
                double ratio = BudgetMilliseconds / Math.Max(1e-6, elapsedMilliseconds);
                Current = Math.Max(MinIterations, (int)Math.Floor(Current * ratio));
            }
            else if (elapsedMilliseconds < BudgetMilliseconds * 0.5 && Current < MaxIterations)
            {
                Current = Math.Min(MaxIterations, Current + Math.Max(1, Current / 4));
            }
            return Current;
        }

        /// <summary>最大に戻す。</summary>
        public void Reset() => Current = MaxIterations;
    }
}
