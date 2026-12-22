using Newtonsoft.Json;
using System.Collections.Generic;

namespace GameFuse.Models.Shared
{
    /// <summary>
    /// A game variable: a key and a value set on the Game Variables tab of the game's dashboard.
    /// </summary>
    public class GameVariable
    {
        /// <summary>
        /// The variable's unique identifier.
        /// </summary>
        [JsonProperty("id")]
        public int Id { get; internal set; }

        /// <summary>
        /// The variable's key.
        /// </summary>
        [JsonProperty("key")]
        public string Key { get; internal set; }

        /// <summary>
        /// The variable's value.
        /// </summary>
        [JsonProperty("value")]
        public string Value { get; internal set; }
    }

    /// <summary>
    /// What GameFuse knows about the game: its ID, name, description and game variables.
    /// Returned by GameFuseGame.GetAsync.
    /// </summary>
    public class GameFuseGameInfo
    {
        private Dictionary<string, string> _variables;

        /// <summary>
        /// The game's ID.
        /// </summary>
        [JsonProperty("id")]
        public int Id { get; internal set; }

        /// <summary>
        /// The game's name.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; internal set; }

        /// <summary>
        /// The game's description.
        /// </summary>
        [JsonProperty("description")]
        public string Description { get; internal set; }

        /// <summary>
        /// The game variables as the server lists them (ID, key and value each).
        /// </summary>
        [JsonProperty("game_variables")]
        public List<GameVariable> GameVariables { get; internal set; }

        /// <summary>
        /// The game variables by key. Empty when the game has none.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyDictionary<string, string> Variables
        {
            get
            {
                if (_variables == null)
                {
                    var variables = new Dictionary<string, string>();
                    if (GameVariables != null)
                    {
                        foreach (GameVariable variable in GameVariables)
                        {
                            if (variable != null && variable.Key != null) variables[variable.Key] = variable.Value;
                        }
                    }
                    _variables = variables;
                }
                return _variables;
            }
        }

        /// <summary>
        /// Creates a new GameFuseGameInfo with no game variables.
        /// </summary>
        public GameFuseGameInfo()
        {
            GameVariables = new List<GameVariable>();
        }
    }
}
