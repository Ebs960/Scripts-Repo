using System;
using System.Collections.Generic;
using UnityEngine;

// DiplomaticState enum already defined in Civilization.cs, removing duplicate

public enum DealType
{
    Peace,
    War,
    Trade,
    Alliance,
    Vassal
}

// NEW: Diplomatic memory system
[System.Serializable]
public class DiplomaticMemory
{
    public Civilization owner;
    public Dictionary<Civilization, List<DiplomaticEvent>> events = new Dictionary<Civilization, List<DiplomaticEvent>>();
    public Dictionary<Civilization, float> reputation = new Dictionary<Civilization, float>(); // -100 to +100
    public Dictionary<Civilization, int> trustLevel = new Dictionary<Civilization, int>(); // 0-10
    public DiplomaticMemory() { }

    public DiplomaticMemory(Civilization owner)
    {
        this.owner = owner;
    }

    public void RecordEvent(Civilization other, DiplomaticEventType eventType, int severity = 1)
    {
        if (!events.ContainsKey(other))
            events[other] = new List<DiplomaticEvent>();
            
        events[other].Add(new DiplomaticEvent
        {
            eventType = eventType,
            severity = severity,
            turnOccurred = TurnManager.Instance?.round ?? 0
        });
        
        // Update reputation based on event
        if (!reputation.ContainsKey(other))
            reputation[other] = 0f;
            
        float reputationChange = GetReputationChange(eventType, severity);
        // Apply leader/trait modifiers if owner exists
        if (owner != null && owner.leader != null)
        {
            LeaderData ld = owner.leader;
            float leaderModifier = 1.0f - (ld.aggressiveness / 20f) + (ld.diplomacy / 20f);
            reputationChange *= leaderModifier;
        }
        reputation[other] = Mathf.Clamp(reputation[other] + reputationChange, -100f, 100f);
        
        // Update trust level
        UpdateTrustLevel(other);
    }
    
    private float GetReputationChange(DiplomaticEventType eventType, int severity)
    {
        // Warmonger-style penalties only apply if the observing civilization has reached SteamAge.
        bool observerIsSteam = owner != null && owner.HasReachedTechAge(TechAge.SteamAge);

        switch (eventType)
        {
            case DiplomaticEventType.BrokePeace:
                return observerIsSteam ? -20f * severity : 0f;
            case DiplomaticEventType.DeclaredWar:
                return observerIsSteam ? -15f * severity : 0f;
            case DiplomaticEventType.AttackedAlly:
                return observerIsSteam ? -25f * severity : 0f;
            case DiplomaticEventType.Denounced:
                return -10f * severity; // Denouncements are lower-impact and always recognized
            case DiplomaticEventType.RefusedTrade:
                return -2f * severity;
            case DiplomaticEventType.AcceptedAlliance:
                return 15f * severity;
            case DiplomaticEventType.HonoredTreaty:
                return 5f * severity;
            case DiplomaticEventType.SharedInformation:
                return 3f * severity;
            case DiplomaticEventType.ProvidedAid:
                return 10f * severity;
            default:
                return 0f;
        }
    }
    
    private void UpdateTrustLevel(Civilization other)
    {
        float rep = reputation.GetValueOrDefault(other, 0f);
        int newTrust = rep switch
        {
            >= 80f => 10,
            >= 60f => 8,
            >= 40f => 7,
            >= 20f => 6,
            >= 0f => 5,
            >= -20f => 4,
            >= -40f => 3,
            >= -60f => 2,
            >= -80f => 1,
            _ => 0
        };
        
        trustLevel[other] = newTrust;
    }
    
    public float GetReputation(Civilization other) => reputation.GetValueOrDefault(other, 0f);
    public int GetTrustLevel(Civilization other) => trustLevel.GetValueOrDefault(other, 5);
    
    public bool HasRecentEvent(Civilization other, DiplomaticEventType eventType, int withinTurns = 10)
    {
        if (!events.ContainsKey(other)) return false;
        
        int currentTurn = TurnManager.Instance?.round ?? 0;
        foreach (var evt in events[other])
        {
            if (evt.eventType == eventType && (currentTurn - evt.turnOccurred) <= withinTurns)
                return true;
        }
        return false;
    }
}

[System.Serializable]
public class DiplomaticEvent
{
    public DiplomaticEventType eventType;
    public int severity;
    public int turnOccurred;
}

public enum DiplomaticEventType
{
    BrokePeace,
    DeclaredWar,
    Denounced,
    RefusedTrade,
    AcceptedAlliance,
    HonoredTreaty,
    SharedInformation,
    ProvidedAid,
    AttackedAlly,
    SpiedOn,
    TradedWithEnemy
}

public class DiplomacyManager : MonoBehaviour
{
    public static DiplomacyManager Instance { get; private set; }

    // relations[a][b] == state of 'a' toward 'b'
    private Dictionary<Civilization, Dictionary<Civilization, DiplomaticState>> relations =
        new Dictionary<Civilization, Dictionary<Civilization, DiplomaticState>>();

    // NEW: Each civ has diplomatic memory of others
    private Dictionary<Civilization, DiplomaticMemory> diplomaticMemories = 
        new Dictionary<Civilization, DiplomaticMemory>();

    /// <summary>
    /// Fires when any two civs change their mutual state.
    /// </summary>
    public event Action<Civilization, Civilization, DiplomaticState> OnDiplomacyChanged;
    
    void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        // Initialize empty dictionaries for every civ
        foreach (var civ in CivilizationManager.Instance.GetAllCivs())
        {
            relations[civ] = new Dictionary<Civilization, DiplomaticState>();
            diplomaticMemories[civ] = new DiplomaticMemory(civ);
            
            foreach (var other in CivilizationManager.Instance.GetAllCivs())
            {
                if (other == civ) continue;
                relations[civ][other] = DiplomaticState.Peace;
            }
        }
    }

    /// <summary>
    /// What is the current state between A and B (from A's perspective)?
    /// </summary>
    public DiplomaticState GetRelationship(Civilization a, Civilization b)
    {
        if (relations.TryGetValue(a, out var map) && map.TryGetValue(b, out var state))
            return state;
        return DiplomaticState.Peace;
    }

    /// <summary>
    /// Get diplomatic memory for a civilization
    /// </summary>
    public DiplomaticMemory GetDiplomaticMemory(Civilization civ)
    {
        if (!diplomaticMemories.ContainsKey(civ))
            diplomaticMemories[civ] = new DiplomaticMemory(civ);
        return diplomaticMemories[civ];
    }

    /// <summary>
    /// Returns the reputation the observer currently assigns to the subject, including
    /// reputation granted by the subject's promoted legacies. The stored diplomatic
    /// memory is never changed by this calculation.
    /// </summary>
    public float GetEffectiveReputation(Civilization observer, Civilization subject)
    {
        if (observer == null || subject == null)
            return 0f;

        float reputation = GetDiplomaticMemory(observer).GetReputation(subject);
        if (subject.activeLegacies != null)
        {
            foreach (var legacy in subject.activeLegacies)
                if (legacy != null && legacy.institutions != null)
                    reputation += legacy.institutions.diplomaticOpinionModifier;
        }

        return Mathf.Clamp(reputation, -100f, 100f);
    }

    /// <summary>
    /// Derives trust from effective reputation without writing to the persistent trust
    /// dictionary. This keeps promoted diplomatic legacies reversible and save-safe.
    /// </summary>
    public int GetEffectiveTrustLevel(Civilization observer, Civilization subject)
    {
        float reputation = GetEffectiveReputation(observer, subject);
        return reputation switch
        {
            >= 80f => 10,
            >= 60f => 8,
            >= 40f => 7,
            >= 20f => 6,
            >= 0f => 5,
            >= -20f => 4,
            >= -40f => 3,
            >= -60f => 2,
            >= -80f => 1,
            _ => 0
        };
    }

    /// <summary>
    /// Propose a deal from 'from' to 'to'.  
    /// If 'to' is AI, auto-evaluate; if 'to' is player, fire UI event.
    /// </summary>
    public void ProposeDeal(Civilization from, Civilization to, DealType deal)
    {
        // Already in that state?
        if (GetRelationship(from, to).ToString() == deal.ToString())
            return;

        // If 'to' is not player: enhanced AI evaluation
        if (!to.isPlayerControlled)
        {
            bool accept = EvaluateProposalAI(to, from, deal);
            if (accept) 
            {
                ExecuteDeal(from, to, deal);
                // Record positive diplomatic event
                GetDiplomaticMemory(to).RecordEvent(from, DiplomaticEventType.AcceptedAlliance);
            }
            else
            {
                // Record refusal
                GetDiplomaticMemory(to).RecordEvent(from, DiplomaticEventType.RefusedTrade);
            }
            return;
        }

        // The player is asked at the beginning of his next turn.
        AIStatecraft.OfferToPlayer(from, to, deal);
        SimulationCacheEpoch.BumpWorld();
        OnDiplomacyChanged?.Invoke(from, to, (DiplomaticState)(-1)); 
        // -1 indicates "proposal pending" in UI logic
    }

    /// <summary>
    /// Call this from your UI once the player accepts or rejects a proposal.
    /// </summary>
    public void ResolveProposal(Civilization from, Civilization to, DealType deal, bool accepted)
    {
        if (accepted) 
        {
            ExecuteDeal(from, to, deal);
            GetDiplomaticMemory(from).RecordEvent(to, DiplomaticEventType.AcceptedAlliance);
        }
        else
        {
            GetDiplomaticMemory(from).RecordEvent(to, DiplomaticEventType.RefusedTrade);
        }
    }

    /// <summary>
    /// Actually enact the deal: update both sides' state (symmetric).
    /// Returns false if blocked by a council veto.
    /// </summary>
    private bool ExecuteDeal(Civilization a, Civilization b, DealType deal)
    {
        // Council vote: war declarations must pass the proposing civ's Royal Council
        if (deal == DealType.War)
        {
            var voteResult = CouncilVoteService.EvaluateAndRecord(a, new CouncilProposalContext
            {
                domains = VetoDomain.WarDeclaration,
                targetCivilization = b,
                description = $"Declare war on {b?.civData?.civName ?? b?.name}",
            });
            CouncilVoteService.NotifyPlayer(a, voteResult);
            if (!voteResult.passed)
            {
                Debug.Log($"[DiplomacyManager] War declaration by {a.civData?.civName ?? a.name} " +
                          $"rejected by council vote ({voteResult.yesVotes}\u2013{voteResult.noVotes}).");
                return false;
            }
        }

        var newState = (DiplomaticState)Enum.Parse(typeof(DiplomaticState), deal.ToString());

        relations[a][b] = newState;
        relations[b][a] = newState;

        // Hook: create a VassalContract when a vassal deal is executed.
        // 'a' proposed the deal so 'a' is the overlord; 'b' becomes the subject.
        if (deal == DealType.Vassal && SubjectManager.Instance != null)
        {
            int currentTurn = TurnManager.Instance?.round ?? 0;
            // Capitulated = AI accepted because it was far weaker (ratio < 0.5 in EvaluateProposalAI)
            float aStr = CivilizationManager.Instance?.ComputeMilitaryStrength(a) + 1f ?? 1f;
            float bStr = CivilizationManager.Instance?.ComputeMilitaryStrength(b) + 1f ?? 1f;
            bool capitulated = (bStr / aStr) < 0.5f;
            SubjectManager.Instance.CreateContract(a, b,
                goldPct:     0.10f,
                capitulated: capitulated,
                currentTurn: currentTurn);
        }

        SimulationCacheEpoch.BumpWorld();
        OnDiplomacyChanged?.Invoke(a, b, newState);
        OnDiplomacyChanged?.Invoke(b, a, newState);
        return true;
    }

    /// <summary>
    /// Enhanced AI logic with personality, memory, and situational awareness
    /// </summary>
    private bool EvaluateProposalAI(Civilization ai, Civilization other, DealType deal)
    {
        // Get leader personality from leadership traits if available
        float personalityFactor = 1.0f;
        if (ai.leader != null)
        {
            LeaderData leader = ai.leader;
            
            switch (deal)
            {
                case DealType.Peace:
                    // Less aggressive leaders more likely to accept peace
                    personalityFactor = 1.0f - (leader.aggressiveness / 10.0f) + (leader.diplomacy / 20.0f);
                    // Diplomatic secondary agenda nudges toward peace
                    if (leader.secondaryAgenda == LeaderAgenda.Diplomatic) personalityFactor += 0.15f;
                    break;
                case DealType.War:
                    // More aggressive leaders more likely to accept war
                    personalityFactor = leader.aggressiveness / 10.0f;
                    // Militaristic secondary agenda makes war more palatable
                    if (leader.secondaryAgenda == LeaderAgenda.Militaristic) personalityFactor += 0.1f;
                    break;
                case DealType.Alliance:
                    // Alliance-preferring leaders more likely to accept
                    personalityFactor = leader.diplomacy / 10.0f;
                    personalityFactor *= leader.prefersAlliance ? 1.5f : 1.0f;
                    personalityFactor *= leader.isIsolationist ? 0.5f : 1.0f;
                    // Diplomatic secondary agenda boosts alliance acceptance
                    if (leader.secondaryAgenda == LeaderAgenda.Diplomatic) personalityFactor *= 1.25f;
                    break;
                case DealType.Trade:
                    // Trade-preferring leaders more likely to accept
                    personalityFactor = leader.diplomacy / 10.0f;
                    personalityFactor *= leader.prefersTrade ? 1.5f : 1.0f;
                    // Economic secondary agenda boosts trade acceptance
                    if (leader.secondaryAgenda == LeaderAgenda.Economic) personalityFactor *= 1.25f;
                    break;
                case DealType.Vassal:
                    // Isolationist leaders less likely to become vassals
                    personalityFactor = 1.0f - (leader.isIsolationist ? 0.3f : 0.0f);
                    // Isolationist secondary agenda also resists vassalage
                    if (leader.secondaryAgenda == LeaderAgenda.Isolationist) personalityFactor -= 0.15f;
                    break;
            }
        }

        // NEW: Factor in diplomatic memory and reputation
        var memory = GetDiplomaticMemory(ai);
        float reputationModifier = GetEffectiveReputation(ai, other) / 100f; // -1 to +1
        int trustLevel = GetEffectiveTrustLevel(ai, other);
        
        // Trust affects willingness to make deals
        float trustModifier = (trustLevel - 5) / 10f; // -0.5 to +0.5
        
        // Check for recent betrayals
        if (memory.HasRecentEvent(other, DiplomaticEventType.BrokePeace, 20))
        {
            personalityFactor *= 0.3f; // Much less likely to trust
        }
        
        // Check for recent positive interactions
        if (memory.HasRecentEvent(other, DiplomaticEventType.HonoredTreaty, 10))
        {
            personalityFactor *= 1.3f; // More likely to trust
        }

        float myStrength    = CivilizationManager.Instance.ComputeMilitaryStrength(ai) + 1f;
        float theirStrength = CivilizationManager.Instance.ComputeMilitaryStrength(other) + 1f;
        float ratio = myStrength / theirStrength;

        // Apply all modifiers
        ratio *= personalityFactor * (1 + reputationModifier + trustModifier);

        // NEW: Consider shared enemies and allies
        float diplomaticContext = CalculateDiplomaticContext(ai, other, deal);
        ratio *= diplomaticContext;

        switch (deal)
        {
            case DealType.War:
                // accept war if stronger, but consider reputation cost
                return ratio > 1.1f && !memory.HasRecentEvent(other, DiplomaticEventType.AcceptedAlliance, 15);
            case DealType.Peace:
                // accept peace if losing or if reputation is very bad
                return ratio < 0.9f || reputationModifier < -0.5f || ai.warWeariness > 0.3f; // a tired people wants its sons back
            case DealType.Alliance:
                // more likely if enemies of shared rivals and good reputation
                return ratio >= 0.8f && reputationModifier > -0.3f && trustLevel >= 4;
            case DealType.Trade:
                // consider reputation and recent trade history
                return reputationModifier > -0.7f && !memory.HasRecentEvent(other, DiplomaticEventType.TradedWithEnemy, 5);
            case DealType.Vassal:
                // only if far weaker and trust is reasonable
                return ratio < 0.5f && trustLevel >= 3;
            default:
                return false;
        }
    }

    /// <summary>
    /// Calculate diplomatic context based on shared enemies, allies, etc.
    /// </summary>
    private float CalculateDiplomaticContext(Civilization ai, Civilization other, DealType deal)
    {
        float contextModifier = 1.0f;
        
        // Count shared enemies
        int sharedEnemies = 0;
        int sharedAllies = 0;
        
        foreach (var civ in CivilizationManager.Instance.GetAllCivs())
        {
            if (civ == ai || civ == other) continue;
            
            var aiRelation = GetRelationship(ai, civ);
            var otherRelation = GetRelationship(other, civ);
            
            if (aiRelation == DiplomaticState.War && otherRelation == DiplomaticState.War)
                sharedEnemies++;
            else if (aiRelation == DiplomaticState.Alliance && otherRelation == DiplomaticState.Alliance)
                sharedAllies++;
        }
        
        // Shared enemies make alliances more likely
        if (deal == DealType.Alliance && sharedEnemies > 0)
            contextModifier *= 1.0f + (sharedEnemies * 0.3f);
            
        // Shared allies make war less likely
        if (deal == DealType.War && sharedAllies > 0)
            contextModifier *= 1.0f - (sharedAllies * 0.2f);
            
        return contextModifier;
    }

    /// <summary>
    /// Set the diplomatic state between two civilizations directly.
    /// </summary>
    public void SetState(Civilization a, Civilization b, DiplomaticState state)
    {
        if (!relations.ContainsKey(a)) relations[a] = new Dictionary<Civilization, DiplomaticState>();
        if (!relations.ContainsKey(b)) relations[b] = new Dictionary<Civilization, DiplomaticState>();
        
        var oldState = relations[a].GetValueOrDefault(b, DiplomaticState.Peace);
        
        relations[a][b] = state;
        relations[b][a] = state;

        // Record diplomatic events based on state changes
        if (oldState != state)
        {
            RecordStateChangeEvents(a, b, oldState, state);
        }

        // If an overlord declares war, drag in its subjects.
        // If peace is made, subjects follow.
        if (state == DiplomaticState.War && SubjectManager.Instance != null)
        {
            DragSubjectsIntoWar(a, b);
            DragSubjectsIntoWar(b, a); // target's subjects also join against the aggressor
        }
        else if (state == DiplomaticState.Peace && SubjectManager.Instance != null)
        {
            DragSubjectsIntoPeace(a, b);
        }

        // Dissolve vassal contracts when war starts between overlord and subject
        if (state == DiplomaticState.War && SubjectManager.Instance != null)
        {
            var existingContract = SubjectManager.Instance.GetContract(a, b)
                                ?? SubjectManager.Instance.GetContract(b, a);
            if (existingContract != null)
                SubjectManager.Instance.DissolveContract(existingContract.overlord, existingContract.subject);
        }

        SimulationCacheEpoch.BumpWorld();
        OnDiplomacyChanged?.Invoke(a, b, state);
        OnDiplomacyChanged?.Invoke(b, a, state);
        if (oldState != state) TradeNetworkManager.Instance?.NotifyDiplomaticAccessChanged(a, b);
    }

    /// <summary>
    /// When 'overlord' goes to war with 'target', drag its subjects into the war.
    /// </summary>
    private void DragSubjectsIntoWar(Civilization overlord, Civilization target)
    {
        if (SubjectManager.Instance == null) return;
        var subjects = SubjectManager.Instance.GetSubjects(overlord);
        foreach (var contract in subjects)
        {
            var subject = contract.subject;
            if (subject == null || subject == target) continue;
            if (!SubjectManager.Instance.CanDeclareWar(subject, target)) continue;

            // Set war state without re-triggering this hook (update dict directly)
            if (!relations.ContainsKey(subject)) relations[subject] = new Dictionary<Civilization, DiplomaticState>();
            if (!relations.ContainsKey(target))  relations[target]  = new Dictionary<Civilization, DiplomaticState>();
            relations[subject][target] = DiplomaticState.War;
            relations[target][subject] = DiplomaticState.War;

            SimulationCacheEpoch.BumpWorld();
            OnDiplomacyChanged?.Invoke(subject, target, DiplomaticState.War);
            OnDiplomacyChanged?.Invoke(target, subject, DiplomaticState.War);

            // Fulfil military obligation: transfer unit access to overlord
            SubjectManager.Instance.FulfilMilitaryObligation(contract, TurnManager.Instance?.round ?? 0);

            Debug.Log($"[DiplomacyManager] Subject {subject.civData?.civName ?? subject.name} " +
                      $"dragged into war against {target.civData?.civName ?? target.name} by overlord.");
        }
    }

    /// <summary>
    /// When 'a' and 'b' make peace, subjects of each follow.
    /// </summary>
    private void DragSubjectsIntoPeace(Civilization a, Civilization b)
    {
        if (SubjectManager.Instance == null) return;
        foreach (var civ in new[] { a, b })
        {
            var subjects = SubjectManager.Instance.GetSubjects(civ);
            foreach (var contract in subjects)
            {
                var subject = contract.subject;
                if (subject == null) continue;
                var other = civ == a ? b : a;
                if (!relations.ContainsKey(subject)) continue;
                if (relations[subject].GetValueOrDefault(other, DiplomaticState.Peace) != DiplomaticState.War) continue;

                relations[subject][other] = DiplomaticState.Peace;
                relations[other][subject] = DiplomaticState.Peace;
                SimulationCacheEpoch.BumpWorld();
                OnDiplomacyChanged?.Invoke(subject, other, DiplomaticState.Peace);
                OnDiplomacyChanged?.Invoke(other, subject, DiplomaticState.Peace);
            }
        }
    }
    
    /// <summary>
    /// Record appropriate diplomatic events when states change
    /// </summary>
    private void RecordStateChangeEvents(Civilization a, Civilization b, DiplomaticState oldState, DiplomaticState newState)
    {
        if (oldState == DiplomaticState.Peace && newState == DiplomaticState.War)
        {
            GetDiplomaticMemory(a).RecordEvent(b, DiplomaticEventType.DeclaredWar);
            GetDiplomaticMemory(b).RecordEvent(a, DiplomaticEventType.DeclaredWar);
        }
        else if (oldState == DiplomaticState.War && newState == DiplomaticState.Peace)
        {
            GetDiplomaticMemory(a).RecordEvent(b, DiplomaticEventType.HonoredTreaty);
            GetDiplomaticMemory(b).RecordEvent(a, DiplomaticEventType.HonoredTreaty);
        }
        else if (newState == DiplomaticState.Alliance)
        {
            GetDiplomaticMemory(a).RecordEvent(b, DiplomaticEventType.AcceptedAlliance);
            GetDiplomaticMemory(b).RecordEvent(a, DiplomaticEventType.AcceptedAlliance);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  COMPLEX DEAL EVALUATION  (multi-item DiplomaticOffer support)
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// Evaluate a multi-item <see cref="DiplomaticOffer"/> from the AI's perspective.
    /// Returns true if the AI would accept the deal.
    /// </summary>
    public bool EvaluateComplexDeal(Civilization ai, DiplomaticOffer offer)
    {
        if (offer == null || offer.IsEmpty) return false;

        // --- personality & memory modifiers ---
        float personalityBias = 1f;
        if (ai.leader != null)
        {
            personalityBias += ai.leader.diplomacy / 20f;  // diplomatic leaders are more flexible
            if (ai.leader.prefersTrade) personalityBias += 0.15f;
        }

        var memory = GetDiplomaticMemory(ai);
        float rep = GetEffectiveReputation(ai, offer.proposer) / 100f; // -1..+1
        int trust = GetEffectiveTrustLevel(ai, offer.proposer);

        // Hard refusal if very low trust and recent betrayal
        if (trust <= 1 && memory.HasRecentEvent(offer.proposer, DiplomaticEventType.BrokePeace, 15))
            return false;

        // --- value comparison ---
        // "receiving" = what the AI gets  (proposerItems)
        // "giving"    = what the AI loses (recipientItems)
        float receiving = offer.GetProposerValue(ai);
        float giving    = offer.GetRecipientValue(ai);

        // Apply personality and reputation adjustments
        float adjustedReceiving = receiving * personalityBias * (1 + rep * 0.3f);
        float adjustedGiving    = giving;

        // Trust discount – the AI is suspicious of deals from untrustworthy civs
        if (trust < 5)
            adjustedReceiving *= 0.7f + trust * 0.06f; // 0.7 at trust 0 → 1.0 at trust 5

        // Check for diplomatic action items (peace, alliance, war)
        bool containsPeace    = ContainsDealItemType(offer, DealItemType.MakePeace);
        bool containsAlliance = ContainsDealItemType(offer, DealItemType.Alliance);
        bool containsWar      = ContainsDealItemType(offer, DealItemType.DeclareWarOn);

        if (containsPeace)
        {
            var relation = GetRelationship(ai, offer.proposer);
            if (relation != DiplomaticState.War)
                return false; // can't make peace if not at war

            float myStr    = CivilizationManager.Instance.ComputeMilitaryStrength(ai) + 1f;
            float theirStr = CivilizationManager.Instance.ComputeMilitaryStrength(offer.proposer) + 1f;
            // More likely to accept peace if losing
            if (myStr / theirStr < 0.9f)
                adjustedReceiving += 100f;
        }

        if (containsAlliance)
        {
            if (trust < 4 || rep < -0.3f)
                return false; // won't ally with untrustworthy civs
            adjustedReceiving += 50f;
        }

        if (containsWar)
        {
            if (ai.leader != null && ai.leader.aggressiveness < 4)
                adjustedGiving += 100f; // peaceful leaders weigh war more heavily
        }

        // Final decision: accept if value is roughly fair (ratio >= 0.7)
        if (adjustedGiving < 1f) adjustedGiving = 1f;
        float fairness = adjustedReceiving / adjustedGiving;
        return fairness >= 0.7f;
    }

    /// <summary>
    /// Validates every transfer against the live state before execution. The check is
    /// centralized here so incoming offers and other callers cannot bypass it.
    /// </summary>
    public bool TryValidateComplexDeal(DiplomaticOffer offer, out string reason)
    {
        reason = null;
        if (offer == null) return FailDealValidation("There is no offer to execute.", out reason);
        if (offer.proposer == null || offer.recipient == null || offer.proposer == offer.recipient)
            return FailDealValidation("The proposer and recipient must be distinct existing civilizations.", out reason);
        if (offer.proposerItems == null || offer.recipientItems == null)
            return FailDealValidation("The offer contains an invalid item list.", out reason);
        if (offer.IsEmpty)
            return FailDealValidation("The offer is empty.", out reason);

        var goldTotals = new Dictionary<Civilization, long>();
        var resourceTotals = new Dictionary<Civilization, Dictionary<ResourceData, long>>();
        var transferredTechs = new HashSet<TechData>();
        var transferredCities = new HashSet<City>();

        if (!ValidateDealItems(offer.proposerItems, offer.proposer, offer.recipient, goldTotals,
                resourceTotals, transferredTechs, transferredCities, out reason)
            || !ValidateDealItems(offer.recipientItems, offer.recipient, offer.proposer, goldTotals,
                resourceTotals, transferredTechs, transferredCities, out reason))
            return false;

        foreach (var total in goldTotals)
            if (total.Value > total.Key.gold)
                return FailDealValidation($"{total.Key.civData?.civName ?? total.Key.name} no longer has enough gold.", out reason);

        foreach (var giverTotals in resourceTotals)
            foreach (var total in giverTotals.Value)
                if (giverTotals.Key.GetResourceCount(total.Key) < total.Value)
                    return FailDealValidation($"{giverTotals.Key.civData?.civName ?? giverTotals.Key.name} no longer has enough {total.Key.resourceName}.", out reason);

        return true;
    }

    /// <summary>
    /// Executes all items only after the complete offer passes validation. GoldPerTurn
    /// retains its existing lump-sum-equivalent execution behavior.
    /// </summary>
    public bool ExecuteComplexDeal(DiplomaticOffer offer)
    {
        if (!TryValidateComplexDeal(offer, out string reason))
        {
            Debug.LogWarning($"[DiplomacyManager] Deal was not executed: {reason}");
            return false;
        }

        var from = offer.proposer;
        var to = offer.recipient;

        foreach (var item in offer.proposerItems)
            ExecuteDealItem(item, from, to);

        foreach (var item in offer.recipientItems)
            ExecuteDealItem(item, to, from);

        GetDiplomaticMemory(from).RecordEvent(to, DiplomaticEventType.HonoredTreaty);
        GetDiplomaticMemory(to).RecordEvent(from, DiplomaticEventType.HonoredTreaty);
        return true;
    }

    private static bool ValidateDealItems(List<DealItem> items, Civilization giver, Civilization receiver,
        Dictionary<Civilization, long> goldTotals,
        Dictionary<Civilization, Dictionary<ResourceData, long>> resourceTotals,
        HashSet<TechData> transferredTechs, HashSet<City> transferredCities, out string reason)
    {
        reason = null;
        foreach (var item in items)
        {
            if (item == null)
                return FailDealValidation("The offer contains an empty item.", out reason);

            switch (item.itemType)
            {
                case DealItemType.Gold:
                    if (item.goldAmount <= 0)
                        return FailDealValidation("Gold amounts must be positive.", out reason);
                    AddGoldTotal(goldTotals, giver, item.goldAmount);
                    break;
                case DealItemType.GoldPerTurn:
                    if (item.goldPerTurn <= 0 || item.goldPerTurnDuration <= 0)
                        return FailDealValidation("Gold-per-turn amounts and durations must be positive.", out reason);
                    AddGoldTotal(goldTotals, giver, (long)item.goldPerTurn * item.goldPerTurnDuration);
                    break;
                case DealItemType.Resource:
                    if (item.resource == null || item.resourceAmount <= 0)
                        return FailDealValidation("Resource transfers require a resource and a positive quantity.", out reason);
                    if (!resourceTotals.TryGetValue(giver, out var byResource))
                    {
                        byResource = new Dictionary<ResourceData, long>();
                        resourceTotals[giver] = byResource;
                    }
                    byResource[item.resource] = byResource.GetValueOrDefault(item.resource) + item.resourceAmount;
                    break;
                case DealItemType.Technology:
                    if (item.tech == null || giver.researchedTechs == null || !giver.researchedTechs.Contains(item.tech))
                        return FailDealValidation("A transferred technology must still be known by its giver.", out reason);
                    if (receiver.researchedTechs != null && receiver.researchedTechs.Contains(item.tech))
                        return FailDealValidation($"{receiver.civData?.civName ?? receiver.name} already knows {item.tech.techName}.", out reason);
                    if (!transferredTechs.Add(item.tech))
                        return FailDealValidation("A technology cannot be transferred more than once in one deal.", out reason);
                    break;
                case DealItemType.City:
                    if (item.city == null || item.city.owner != giver || giver.cities == null || !giver.cities.Contains(item.city))
                        return FailDealValidation("A transferred city must still belong to its giver.", out reason);
                    if (item.city.isCapital)
                        return FailDealValidation("A civilization's capital cannot be transferred.", out reason);
                    if (!transferredCities.Add(item.city))
                        return FailDealValidation("A city cannot be transferred more than once in one deal.", out reason);
                    break;
                case DealItemType.MakePeace:
                    if (DiplomacyManager.Instance == null
                        || DiplomacyManager.Instance.GetRelationship(giver, receiver) != DiplomaticState.War)
                        return FailDealValidation("A peace treaty can only be executed while the civilizations are at war.", out reason);
                    break;
                case DealItemType.Alliance:
                    if (DiplomacyManager.Instance == null)
                        return FailDealValidation("Diplomacy is not initialized.", out reason);
                    var state = DiplomacyManager.Instance.GetRelationship(giver, receiver);
                    if (state != DiplomaticState.Peace && state != DiplomaticState.Trade)
                        return FailDealValidation("An alliance can only be formed from peace or trade.", out reason);
                    break;
                case DealItemType.DeclareWarOn:
                    if (item.targetCiv == null || item.targetCiv == giver || item.targetCiv == receiver)
                        return FailDealValidation("A war declaration requires a distinct target civilization.", out reason);
                    if (DiplomacyManager.Instance != null
                        && DiplomacyManager.Instance.GetRelationship(giver, item.targetCiv) == DiplomaticState.War)
                        return FailDealValidation("The giver is already at war with that target.", out reason);
                    break;
                default:
                    return FailDealValidation("The offer contains an unsupported item type.", out reason);
            }
        }

        return true;
    }

    private static void AddGoldTotal(Dictionary<Civilization, long> totals, Civilization giver, long amount)
        => totals[giver] = totals.GetValueOrDefault(giver) + amount;

    private static bool FailDealValidation(string message, out string reason)
    {
        reason = message;
        return false;
    }

    private void ExecuteDealItem(DealItem item, Civilization giver, Civilization receiver)
    {
        switch (item.itemType)
        {
            case DealItemType.Gold:
                int gold = Mathf.Min(item.goldAmount, giver.gold);
                giver.gold -= gold;
                receiver.gold += gold;
                break;

            case DealItemType.GoldPerTurn:
                // Per-turn gold is harder to enforce without a deal tracker.
                // For now, transfer the lump sum equivalent.
                int lump = item.goldPerTurn * item.goldPerTurnDuration;
                lump = Mathf.Min(lump, giver.gold);
                giver.gold -= lump;
                receiver.gold += lump;
                break;

            case DealItemType.Resource:
                if (item.resource != null)
                {
                    int amt = item.resourceAmount;
                    if (giver.resourceStockpile.TryGetValue(item.resource, out int owned))
                        amt = Mathf.Min(amt, owned);
                    else
                        amt = 0;

                    if (amt > 0)
                    {
                        giver.resourceStockpile[item.resource] = giver.resourceStockpile.GetValueOrDefault(item.resource) - amt;
                        receiver.resourceStockpile[item.resource] = receiver.resourceStockpile.GetValueOrDefault(item.resource) + amt;
                    }
                }
                break;

            case DealItemType.Technology:
                if (item.tech != null && !receiver.researchedTechs.Contains(item.tech))
                    receiver.HandleTechResearched(item.tech);
                break;

            case DealItemType.City:
                if (item.city != null && giver.cities.Contains(item.city))
                {
                    TradeNetworkManager.Instance?.RemoveCityNode(item.city);
                    giver.cities.Remove(item.city);
                    receiver.cities.Add(item.city);
                    item.city.owner = receiver;
                    item.city.RefreshCityVisual();
                    TradeNetworkManager.EnsureInstance().RegisterCityNode(item.city);
                }
                break;

            case DealItemType.MakePeace:
                SetState(giver, receiver, DiplomaticState.Peace);
                break;

            case DealItemType.Alliance:
                SetState(giver, receiver, DiplomaticState.Alliance);
                break;

            case DealItemType.DeclareWarOn:
                if (item.targetCiv != null)
                    SetState(giver, item.targetCiv, DiplomaticState.War);
                break;
        }
    }

    private static bool ContainsDealItemType(DiplomaticOffer offer, DealItemType type)
    {
        foreach (var item in offer.proposerItems)
            if (item.itemType == type) return true;
        foreach (var item in offer.recipientItems)
            if (item.itemType == type) return true;
        return false;
    }
}
