using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class HumanBotNameProperties
    {
        [ServerProperty("bots", "bot_names_human", "Name bots with real, ordinary first names that match their gender (mostly American, some German, French and Russian; plain letters only) instead of the 2003-style generator. A name that is taken gets a surname joined on (Scottbrown).", true)]
        public static bool ENABLED;
    }

    /// <summary>
    /// Ordinary human names for bots (owner 2026-12-23): real first names that match the bot's gender, from a few cultures, plain A-Z only
    /// (no accents, no Asian names). Words players say in chat are left out (Will, Mark, Grace...). Pure.
    /// </summary>
    public static class HumanBotNames
    {
        private static readonly string[] UsMale = "Michael Nicholas Scott Steven James John Robert David Daniel Matthew Andrew Joshua Christopher Brian Kevin Eric Jason Ryan Justin Brandon Tyler Jacob Ethan Logan Dylan Nathan Aaron Adam Patrick Sean Timothy Thomas Charles Joseph Anthony Gregory Jeffrey Raymond Dennis Walter Henry Frank Gary Larry Jerry Douglas Peter Keith Roger Carl Randy Travis Cody Derek Evan Austin Caleb Eli Isaac Owen Luke Jack Wyatt Carter Hunter Colton Garrett Brett Craig Dale Wayne Russell Eugene Lance Todd".Split(' ');
        private static readonly string[] UsFemale = "Mary Vicki Emily Jennifer Jessica Ashley Sarah Amanda Melissa Nicole Stephanie Heather Amber Megan Rachel Lauren Kayla Brittany Samantha Katherine Elizabeth Susan Linda Barbara Patricia Karen Nancy Deborah Sandra Donna Carol Michelle Laura Angela Kimberly Christina Tiffany Crystal Danielle Rebecca Julie Teresa Pamela Cheryl Brenda Janet Diane Kathleen Amy Anna Hannah Abigail Madison Olivia Chloe Natalie Alyssa Courtney Whitney Erin Holly Shannon Tamara Wendy Tracy Beth Dana Jill Lori Gina Kelly Misty Candace".Split(' ');
        private static readonly string[] GermanMale = "Hans Klaus Dieter Jurgen Stefan Wolfgang Matthias Dirk Rainer Helmut Horst Manfred Gunter Lars Jens Uwe Axel Bernd Detlef Fritz Otto Heinrich Ludwig Karl Werner Florian Tobias Moritz Maximilian".Split(' ');
        private static readonly string[] GermanFemale = "Anke Birgit Brigitte Claudia Gisela Heike Ingrid Jutta Karin Monika Petra Renate Sabine Silke Ursula Ute Greta Heidi Lena Marlene Hannelore Katja Franziska Annika".Split(' ');
        private static readonly string[] FrenchMale = "Jean Pierre Louis Henri Etienne Antoine Claude Francois Jacques Michel Philippe Laurent Olivier Thierry Gaston Marcel Rene Lucien Armand Gilles Bastien Julien Mathieu Remy Sylvain".Split(' ');
        private static readonly string[] FrenchFemale = "Marie Sophie Camille Colette Brigitte Celine Delphine Elodie Genevieve Isabelle Jeanne Josephine Juliette Lucie Margaux Mireille Nadine Odette Simone Solange Yvette Aurelie Chantal Noemie".Split(' ');
        private static readonly string[] RussianMale = "Ivan Dmitri Sergei Alexei Nikolai Vladimir Boris Pavel Andrei Yuri Oleg Igor Mikhail Viktor Anatoly Konstantin Maxim Roman Stanislav Gleb Timur Fyodor Leonid Arkady".Split(' ');
        private static readonly string[] RussianFemale = "Natasha Olga Tatiana Irina Svetlana Elena Galina Katya Larisa Lyudmila Marina Nadezhda Oksana Polina Tamara Vera Yulia Zoya Anya Daria Ksenia Alina Valentina Inna".Split(' ');
        private static readonly string[] UsSurnames = "Smith Johnson Williams Brown Jones Miller Davis Wilson Anderson Taylor Thomas Moore Martin Jackson Thompson White Harris Clark Lewis Robinson Walker Young Allen King Wright Scott Hill Green Adams Baker Nelson Carter Mitchell Roberts Turner Phillips Campbell Parker Evans Edwards Collins Stewart Morris Murphy Cook Rogers Morgan Cooper Reed Bailey Bell".Split(' ');
        private static readonly string[] OtherSurnames = "Mueller Schmidt Schneider Fischer Weber Wagner Becker Hoffman Koch Richter Dubois Moreau Laurent Simon Michel Lefebvre Petrov Ivanov Smirnov Volkov Sokolov Popov Kozlov Novak".Split(' ');

        private static readonly HashSet<string> ChatWords = new(StringComparer.OrdinalIgnoreCase)
            { "Will", "Mark", "Grace", "Rose", "Faith", "Hope", "Joy", "Dawn", "Rich", "Bill", "Rob", "Art", "Dale", "Wayne", "Frank", "Carol", "Dana", "Jill", "Beth", "Holly", "Misty", "Crystal", "Amber", "Jack", "Dennis", "Cook", "Bell", "King", "Green", "White", "Brown", "Young", "Reed", "Hill", "Baker", "Wright", "Parker", "Carter", "Turner", "Walker" };

        /// <summary>Which culture a roll picks: 55% American, 15% each German, French, Russian. Pure.</summary>
        public static int PickCulture(double roll) => roll < 0.55 ? 0 : roll < 0.70 ? 1 : roll < 0.85 ? 2 : 3;

        public static string[] FirstNames(int culture, bool female) => (culture, female) switch
        {
            (1, false) => GermanMale, (1, true) => GermanFemale,
            (2, false) => FrenchMale, (2, true) => FrenchFemale,
            (3, false) => RussianMale, (3, true) => RussianFemale,
            (_, true) => UsFemale, _ => UsMale,
        };

        public static string[] Surnames(int culture) => culture == 0 ? UsSurnames : OtherSurnames;

        /// <summary>A free name, or null if none was found. <paramref name="taken"/> and <paramref name="rejected"/> work as in EraBotNames.</summary>
        public static string Generate(bool female, Random random, Func<string, bool> taken, Func<string, bool> rejected)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                int culture = PickCulture(random.NextDouble());
                string[] firsts = FirstNames(culture, female).Where(n => !ChatWords.Contains(n)).ToArray();
                string name = firsts[random.Next(firsts.Length)];
                if (taken(name) || (rejected?.Invoke(name) ?? false))
                {
                    string[] last = Surnames(culture).Where(n => !ChatWords.Contains(n)).ToArray();
                    name += last[random.Next(last.Length)].ToLowerInvariant();
                }
                if (name.Length is >= 3 and <= 18 && name.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z') && !taken(name) && !(rejected?.Invoke(name) ?? false))
                    return name;
            }
            return null;
        }
    }
}
