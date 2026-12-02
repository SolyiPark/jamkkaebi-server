using System;
using System.Collections.Generic;

namespace Jamkkaebi.Npc
{
    /// <summary>
    /// 실화 하나를 "들려줬다"고 기록한 표. 반응을 띄우지 못했으면 StoryRotation.Return 으로 되돌린다.
    /// 보통은 직접 다루지 않고 NpcContext.Finish 가 처리한다.
    /// </summary>
    public sealed class StoryTicket
    {
        internal StoryTicket(int relicId, int index, long seq, long previousSeq, int previousPosition, WeakReference previousOwner)
        {
            RelicId = relicId;
            Index = index;
            Seq = seq;
            PreviousSeq = previousSeq;
            PreviousPosition = previousPosition;
            PreviousOwner = previousOwner;
        }

        public int RelicId { get; private set; }

        /// <summary>고른 실화 번호 (0부터).</summary>
        public int Index { get; private set; }

        internal long Seq { get; private set; }

        // 이번에 고르기 전의 기록 (없었으면 -1). 되돌릴 때 그 자리로 돌려놓는다.
        // 그 기록이 반납된 예약으로 밝혀지면(Return 참고) 그 예약이 고르기 전의 기록으로 바뀐다
        internal long PreviousSeq { get; set; }
        internal int PreviousPosition { get; private set; }

        // 고르기 전의 기록을 만든 표 (기록을 Restore 로 되살렸거나 그런 기록이 없었으면 null).
        // 약한 참조다: 그 표를 쥔 곳이 없어지면(반응을 띄우고 끝난 요청) 함께 사라져, 표가 표를 줄줄이 붙잡아 두지 않는다
        internal WeakReference PreviousOwner { get; set; }

        // 이 표의 기록을 빼고 같은 실화를 다시 고른 표 (없으면 null). 이 표가 그 뒤에 반납되면 그 표에게 바로 알린다.
        // 약한 참조다: 그 표를 쥔 곳이 없으면 반납될 수도 없어 알릴 필요가 없다
        internal WeakReference Next { get; set; }

        // 이미 반납했다. 두 번째 반납은 아무것도 하지 않는다
        internal bool Returned { get; set; }
    }

    /// <summary>
    /// 도깨비마다 실화 이야기를 돌려 가며 고른다. 다 들려줄 때까지 같은 이야기를 다시 고르지 않고,
    /// 다 들려준 뒤에는 가장 오래전에 들려준 것부터 고른다 (그래서 바로 앞 이야기를 연달아 고르는 일이 없다).
    ///
    /// <para>쓰는 법: 컨텍스트 구성기가 이야기 듣기 요청을 만들 때 Take 로 번호를 받아
    /// verified_story(그 실화 문장)와 story_index(번호)를 사실에 넣는다. SLM 이 실패해 규칙 기반 생성기로 넘어가도
    /// 같은 번호의 이야기 대사가 나온다. 어느 실화를 들려줄지는 게임이 정한다 — 작은 모델에게 여럿 중 안 한 것을
    /// 고르게 하면 자주 틀린다.</para>
    ///
    /// <para>되돌리기: 화면을 닫거나 다른 도깨비로 바꿔 반응이 버려지면 Return(ticket) 으로 그 실화를
    /// "안 들려줌"(고르기 전 자리)으로 되돌린다. 그사이 다른 요청이 고른 실화는 건드리지 않고,
    /// 같은 실화를 그 뒤에 다시 들려줬으면 되돌리지 않는다. 그 뒤의 예약까지 버려지면, 뒤의 표는 앞서 버려진 예약이 아니라
    /// 실제로 들려준 마지막 기록의 자리로 되돌린다.</para>
    ///
    /// <para>앱을 껐다 켜도 이어 가려면 History 를 저장했다가 Restore 로 되돌린다.</para>
    /// </summary>
    public sealed class StoryRotation
    {
        private readonly object gate = new object();

        // 도깨비별로 들려준 기록. 앞이 오래된 것, 뒤가 최근 것. 번호마다 한 번만 들어 있다
        private readonly Dictionary<int, List<Entry>> told = new Dictionary<int, List<Entry>>();
        private long nextSeq;

        /// <summary>
        /// 다음에 들려줄 이야기 번호를 고르고, 들려준 것으로 기록한다. storyCount 가 0 이하면 -1.
        /// 되돌릴 일이 없는 곳(규칙 기반 생성기 등)에서 쓴다. 되돌릴 수 있어야 하면 Take.
        /// </summary>
        public int Next(int relicId, int storyCount)
        {
            StoryTicket ticket = Take(relicId, storyCount);
            return ticket != null ? ticket.Index : -1;
        }

        /// <summary>
        /// Next 와 같게 고르고 기록하되, 되돌릴 때 쓸 표를 돌려준다. storyCount 가 0 이하면 null.
        /// 아직 안 들려준 것이 있으면 그중 앞 번호, 다 들려줬으면 가장 오래전에 들려준 것.
        /// </summary>
        public StoryTicket Take(int relicId, int storyCount)
        {
            if (storyCount <= 0)
            {
                return null;
            }
            lock (gate)
            {
                List<Entry> history = HistoryOf(relicId);
                int pick = -1;
                for (int i = 0; i < storyCount && pick < 0; i++)
                {
                    if (Find(history, i) < 0)
                    {
                        pick = i;
                    }
                }
                if (pick < 0)
                {
                    foreach (Entry entry in history)
                    {
                        if (entry.Index < storyCount)
                        {
                            pick = entry.Index;
                            break;
                        }
                    }
                }
                if (pick < 0)
                {
                    pick = 0;
                }

                int position = Find(history, pick);
                long previousSeq = -1;
                WeakReference previousOwner = null;
                if (position >= 0)
                {
                    previousSeq = history[position].Seq;
                    previousOwner = history[position].Owner;
                    history.RemoveAt(position);
                }
                long seq = ++nextSeq;
                var ticket = new StoryTicket(relicId, pick, seq, previousSeq, position, previousOwner);
                var self = new WeakReference(ticket);
                // 앞의 예약을 쥔 곳이 아직 있으면, 그 예약이 나중에 반납될 때 이 표에게 알릴 수 있게 이어 둔다
                StoryTicket previous = Target(previousOwner);
                if (previous != null)
                {
                    previous.Next = self;
                }
                history.Add(new Entry(pick, seq, self));
                return ticket;
            }
        }

        /// <summary>
        /// 들려주지 못한 실화를 고르기 전 상태로 되돌린다. 되돌렸으면 true.
        /// 이미 되돌렸거나, 같은 실화를 그 뒤에 다시 골랐으면 false (기록은 바꾸지 않는다. 뒤의 표가 반납될 때 이 예약으로 되돌리지 않도록 뒤의 표에 알려만 둔다).
        /// </summary>
        public bool Return(StoryTicket ticket)
        {
            if (ticket == null)
            {
                return false;
            }
            lock (gate)
            {
                if (ticket.Returned)
                {
                    return false;
                }
                ticket.Returned = true;

                List<Entry> history = HistoryOf(ticket.RelicId);
                int position = -1;
                for (int i = 0; i < history.Count; i++)
                {
                    if (history[i].Seq == ticket.Seq)
                    {
                        position = i;
                        break;
                    }
                }
                if (position < 0)
                {
                    // 같은 실화를 그 뒤에 다시 골라 이 표의 기록이 이미 빠져 있다. 기록은 바꿀 것이 없지만,
                    // 뒤의 표가 반납될 때 이 예약을 "들려준 기록"으로 되살리면 안 된다. 그래서 뒤의 표가 든 "고르기 전 기록"을
                    // 지금 바로 이 표가 고르기 전의 기록으로 바꿔 둔다. 뒤의 표에 적어 두므로 이 표가 사라져도(GC) 잃지 않고,
                    // 따로 모아 두는 목록이 없어 쌓이지도 않는다. 뒤의 표를 쥔 곳이 없으면 반납될 수 없으니 할 일이 없다
                    StoryTicket next = Target(ticket.Next);
                    if (next != null && !next.Returned && next.PreviousSeq == ticket.Seq)
                    {
                        next.PreviousSeq = ticket.PreviousSeq;
                        next.PreviousOwner = ticket.PreviousOwner;
                        // 더 앞의 예약도 나중에 반납되면 이 표를 건너뛰고 뒤의 표에게 알리도록 잇는다
                        StoryTicket previous = Target(ticket.PreviousOwner);
                        if (previous != null)
                        {
                            previous.Next = ticket.Next;
                        }
                    }
                    return false;
                }
                history.RemoveAt(position);
                // 고르기 전의 기록이 -1 이면 한 번도 들려준 적이 없는 실화다 ("안 들려줌"으로 둔다).
                // 그사이 반납된 예약은 위에서 이미 건너뛰어 두었으므로, 여기 남은 것은 실제로 들려준 마지막 기록이다
                if (ticket.PreviousSeq >= 0)
                {
                    // 전에 들려준 적이 있던 실화면 원래 자리(오래된 순서)로 돌려놓는다
                    long seq = ticket.PreviousSeq;
                    int restoredPosition = history.FindIndex(entry => entry.Seq > seq);
                    history.Insert(restoredPosition < 0 ? history.Count : restoredPosition, new Entry(ticket.Index, seq, ticket.PreviousOwner));
                }
                return true;
            }
        }

        /// <summary>들려준 순서(오래된 것부터). 저장용 복사본이다.</summary>
        public List<int> History(int relicId)
        {
            lock (gate)
            {
                var indices = new List<int>();
                foreach (Entry entry in HistoryOf(relicId))
                {
                    indices.Add(entry.Index);
                }
                return indices;
            }
        }

        /// <summary>저장해 둔 History 로 되돌린다. 음수와 겹치는 번호는 버린다.</summary>
        public void Restore(int relicId, IEnumerable<int> history)
        {
            lock (gate)
            {
                var restored = new List<Entry>();
                if (history != null)
                {
                    foreach (int i in history)
                    {
                        if (i >= 0 && Find(restored, i) < 0)
                        {
                            restored.Add(new Entry(i, ++nextSeq, null));
                        }
                    }
                }
                told[relicId] = restored;
            }
        }

        private List<Entry> HistoryOf(int relicId)
        {
            List<Entry> history;
            if (!told.TryGetValue(relicId, out history))
            {
                history = new List<Entry>();
                told[relicId] = history;
            }
            return history;
        }

        private static StoryTicket Target(WeakReference reference)
        {
            return reference != null ? reference.Target as StoryTicket : null;
        }

        private static int Find(List<Entry> history, int index)
        {
            for (int i = 0; i < history.Count; i++)
            {
                if (history[i].Index == index)
                {
                    return i;
                }
            }
            return -1;
        }

        private struct Entry
        {
            public readonly int Index;
            public readonly long Seq;

            // 이 기록을 만든 표 (Restore 로 되살린 기록이면 null). 약한 참조라 기록이 표를 붙잡아 두지 않는다
            public readonly WeakReference Owner;

            public Entry(int index, long seq, WeakReference owner)
            {
                Index = index;
                Seq = seq;
                Owner = owner;
            }
        }
    }
}
