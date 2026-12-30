using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameChat
{
    // Shortcodes such as :fire: that work from any keyboard, plus search for the picker.
    public static class Emoji
    {
        static readonly KeyValuePair<string, string>[] all =
            ("joy 😂|smile 😄|grin 😁|laughing 😆|sweat_smile 😅|rofl 🤣|slight_smile 🙂|wink 😉|blush 😊|heart_eyes 😍|kissing_heart 😘|yum 😋|stuck_out_tongue 😛|sunglasses 😎|nerd 🤓|thinking 🤔|neutral 😐|expressionless 😑|unamused 😒|rolling_eyes 🙄|grimacing 😬|relieved 😌|sleeping 😴|sob 😭|cry 😢|angry 😠|rage 😡|scream 😱|flushed 😳|dizzy_face 😵|exploding_head 🤯|skull 💀|clown 🤡|ghost 👻|alien 👽|robot 🤖|poop 💩|pleading 🥺|partying 🥳|salute 🫡|melting 🫠|shrug 🤷|facepalm 🤦|eyes 👀|brain 🧠|" +
             "fire 🔥|thumbsup 👍|+1 👍|thumbsdown 👎|-1 👎|ok_hand 👌|clap 👏|pray 🙏|wave 👋|muscle 💪|fist 👊|handshake 🤝|raised_hands 🙌|point_right 👉|point_left 👈|point_up 👆|point_down 👇|v ✌️|crossed_fingers 🤞|" +
             "heart ❤️|orange_heart 🧡|yellow_heart 💛|green_heart 💚|blue_heart 💙|purple_heart 💜|black_heart 🖤|broken_heart 💔|sparkles ✨|star ⭐|boom 💥|100 💯|tada 🎉|trophy 🏆|medal 🏅|crown 👑|gem 💎|money 💰|bulb 💡|warning ⚠️|check ✅|x ❌|question ❓|exclamation ❗|zzz 💤|hourglass ⏳|bell 🔔|lock 🔒|key 🔑|gift 🎁|" +
             "game 🎮|joystick 🕹️|dice 🎲|dart 🎯|sword 🗡️|swords ⚔️|shield 🛡️|bow 🏹|bomb 💣|hammer 🔨|wrench 🔧|pick ⛏️|axe 🪓|rocket 🚀|ufo 🛸|car 🚗|race_car 🏎️|checkered_flag 🏁|helicopter 🚁|boat ⛵|tent ⛺|castle 🏰|house 🏠|map 🗺️|compass 🧭|sun ☀️|moon 🌙|cloud ☁️|rain 🌧️|snow ❄️|zap ⚡|earth 🌍|" +
             "beer 🍺|beers 🍻|coffee ☕|pizza 🍕|burger 🍔|cake 🍰|cookie 🍪|popcorn 🍿|dog 🐶|cat 🐱|wolf 🐺|bear 🐻|frog 🐸|chicken 🐔|dragon 🐉|snake 🐍|spider 🕷️|zombie 🧟|mage 🧙|ninja 🥷|afk 🚶|brb ⏳|gg 🤝")
            .Split('|').Select(p => p.Split(' ')).Select(p => new KeyValuePair<string, string>(p[0], p[1])).ToArray();
        static readonly Dictionary<string, string> byName = all.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);

        // Only known names change, so times and addresses like 12:30:45 are left alone.
        public static string Expand(string text)
        {
            return Regex.Replace(text, @"(?<![\w/]):([\w+\-]{1,24}):", m => { string e; return byName.TryGetValue(m.Groups[1].Value, out e) ? e : m.Value; });
        }

        public static IEnumerable<KeyValuePair<string, string>> Search(string part, int max)
        {
            return all.Where(p => p.Key.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(p => p.Key.StartsWith(part, StringComparison.OrdinalIgnoreCase) ? 0 : 1).Take(max);
        }
    }
}
