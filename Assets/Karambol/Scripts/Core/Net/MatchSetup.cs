using System;

namespace Karambol.Core.Net
{
    /// <summary>Who plays a player slot in a networked match.</summary>
    [Serializable]
    public struct PlayerSlot
    {
        public string Name;

        /// <summary>Network peer that controls the slot, or -1 for a bot run by the host.</summary>
        public int Peer;

        /// <summary>Bot strength when <see cref="Peer"/> is -1 (also used if the player leaves).</summary>
        public AiDifficulty BotLevel;

        /// <summary>
        /// The player's lasting identity (their online account id; empty for bots and the test network). Peer ids
        /// change when the table moves to a new host; this finds the same player's seat again.
        /// </summary>
        public string Id;

        public bool IsBot => Peer < 0;

        public static PlayerSlot Human(string name, int peer, string id = "") => new PlayerSlot { Name = name, Peer = peer, BotLevel = AiDifficulty.Normal, Id = id ?? "" };

        public static PlayerSlot Bot(string name, AiDifficulty level) => new PlayerSlot { Name = name, Peer = -1, BotLevel = level };
    }

    /// <summary>Everything needed to set up the same match on every peer.</summary>
    [Serializable]
    public sealed class MatchSetup
    {
        public GameMode Mode = GameMode.Singles;

        /// <summary>How long the match runs: ICF modes as named; points games are one board when Quick, else a round.</summary>
        public MatchLength Length = MatchLength.Quick;

        /// <summary>Who breaks the first board of a points game (drawn by the host). ICF modes: player 0.</summary>
        public int FirstPlayer;

        public PlayerSlot[] Players = Array.Empty<PlayerSlot>();

        /// <summary>
        /// Board friction for the match (<see cref="PhysicsConfig.TableDeceleration"/>), from the host's powder
        /// setting. Sent bit-exact, so every peer simulates with exactly the same number whatever its own setting.
        /// </summary>
        public double TableDeceleration = BoardPowder.ToDeceleration(BoardPowder.Default);

        /// <summary>
        /// Powder wear for the match (<see cref="PhysicsConfig.PowderWearFactor"/>, 1 = none), from the host's
        /// setting. Sent bit-exact like the friction, so every peer wears the board identically.
        /// </summary>
        public double PowderWearFactor = 1;

        public int PlayerCount => Players.Length;

        /// <summary>A copy (the players too), to change for a new host without touching this one.</summary>
        public MatchSetup Copy()
        {
            var copy = (MatchSetup)MemberwiseClone();
            copy.Players = (PlayerSlot[])Players.Clone();
            return copy;
        }

        /// <summary>A copy of <paramref name="template"/> with this match's board friction.</summary>
        public PhysicsConfig CreatePhysics(PhysicsConfig template)
        {
            PhysicsConfig physics = (template ?? new PhysicsConfig()).Clone();

            // Values from the network are checked: NaN or a silly number would stall or break the simulation.
            bool sane = TableDeceleration >= 0 && TableDeceleration <= 10;
            physics.TableDeceleration = sane ? TableDeceleration : BoardPowder.ToDeceleration(BoardPowder.Default);
            bool saneWear = PowderWearFactor >= 1 && PowderWearFactor <= BoardPowder.WearFactor(1);
            physics.PowderWearFactor = saneWear ? PowderWearFactor : 1;
            return physics;
        }

        /// <summary>Builds the rule set for this setup. The same setup gives the same rules on every peer.</summary>
        public IMatch CreateMatch()
        {
            switch (Mode)
            {
                case GameMode.Singles:
                case GameMode.Doubles:
                {
                    RulesConfig rules = new RulesConfig().WithLength(Length);
                    return new CarromGame(rules, Mode == GameMode.Doubles ? 4 : 2);
                }

                case GameMode.Solo:
                    return new FreestyleGame(1);

                default:
                {
                    // Checked like the other values from the network.
                    int first = FirstPlayer >= 0 && FirstPlayer < PlayerCount ? FirstPlayer : 0;
                    return new FreestyleGame(PlayerCount, null, first, Length != MatchLength.Quick);
                }
            }
        }

        /// <summary>Player count each mode needs (free-for-all takes 2-4).</summary>
        public static bool IsValid(GameMode mode, int players) => mode switch
        {
            GameMode.Singles => players == 2,
            GameMode.Doubles => players == 4,
            GameMode.Solo => players == 1,
            _ => players >= 2 && players <= 4,
        };
    }
}
