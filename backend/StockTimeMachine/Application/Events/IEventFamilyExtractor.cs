namespace StockTimeMachine;

// The production seam for the symbolic event layer. The research card
// representation (an LLM EventCard with a closed family enum) is not part of
// the shipped article schema, so the default implementation is a deterministic
// lexical normalizer over the article's own text. Any future card-backed
// extractor plugs in here without touching the similarity contract.
public interface IEventFamilyExtractor
{
    EventFamilySet Extract(string? title, string? description);
}
