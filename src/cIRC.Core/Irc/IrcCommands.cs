namespace CIrc.Core.Irc;

/// <summary>
/// Well known IRCv3 message tag names.
/// </summary>
public static class IrcTagNames
{
    public const string Time = "time";
    public const string MsgId = "msgid";
    public const string Account = "account";
    public const string Batch = "batch";
    public const string Label = "label";
    public const string Bot = "bot";
    public const string Multiline = "draft/multiline-concat";
    public const string Typing = "+typing";
    public const string Reply = "+draft/reply";
    public const string React = "+draft/react";
    public const string ChannelContext = "draft/channel-context";
}

/// <summary>
/// IRC command names used by the client.
/// </summary>
public static class IrcCommands
{
    public const string Cap = "CAP";
    public const string Authenticate = "AUTHENTICATE";
    public const string Pass = "PASS";
    public const string Nick = "NICK";
    public const string User = "USER";
    public const string Oper = "OPER";
    public const string Quit = "QUIT";
    public const string Join = "JOIN";
    public const string Part = "PART";
    public const string Mode = "MODE";
    public const string Topic = "TOPIC";
    public const string Names = "NAMES";
    public const string List = "LIST";
    public const string Invite = "INVITE";
    public const string Kick = "KICK";
    public const string PrivMsg = "PRIVMSG";
    public const string Notice = "NOTICE";
    public const string TagMsg = "TAGMSG";
    public const string Motd = "MOTD";
    public const string Version = "VERSION";
    public const string Stats = "STATS";
    public const string Links = "LINKS";
    public const string Time = "TIME";
    public const string Connect = "CONNECT";
    public const string Trace = "TRACE";
    public const string Admin = "ADMIN";
    public const string Info = "INFO";
    public const string Who = "WHO";
    public const string WhoIs = "WHOIS";
    public const string WhoWas = "WHOWAS";
    public const string Kill = "KILL";
    public const string Ping = "PING";
    public const string Pong = "PONG";
    public const string Error = "ERROR";
    public const string Away = "AWAY";
    public const string Rehash = "REHASH";
    public const string Wallops = "WALLOPS";
    public const string UserHost = "USERHOST";
    public const string Ison = "ISON";
    public const string Monitor = "MONITOR";
    public const string Account = "ACCOUNT";
    public const string ChgHost = "CHGHOST";
    public const string SetName = "SETNAME";
    public const string Batch = "BATCH";
    public const string Fail = "FAIL";
    public const string Warn = "WARN";
    public const string Note = "NOTE";
    public const string Metadata = "METADATA";
    public const string Redirect = "REDIRECT";
    public const string Knock = "KNOCK";
    public const string Silence = "SILENCE";
    public const string Webirc = "WEBIRC";
}

/// <summary>
/// IRC numeric replies.
/// </summary>
public static class IrcNumerics
{
    public const int RPL_WELCOME = 001;
    public const int RPL_YOURHOST = 002;
    public const int RPL_CREATED = 003;
    public const int RPL_MYINFO = 004;
    public const int RPL_ISUPPORT = 005;
    public const int RPL_SNOMASK = 008;
    public const int RPL_REDIR = 010;
    public const int RPL_MAP = 015;
    public const int RPL_YOURID = 042;
    public const int RPL_SAVENICK = 043;
    public const int RPL_ATTEMPTINGJUNC = 050;

    public const int RPL_TRACELINK = 200;
    public const int RPL_STATSLINKINFO = 211;
    public const int RPL_STATSCOMMANDS = 212;
    public const int RPL_ENDOFSTATS = 219;
    public const int RPL_UMODEIS = 221;
    public const int RPL_STATSCONN = 250;
    public const int RPL_LUSERCLIENT = 251;
    public const int RPL_LUSEROP = 252;
    public const int RPL_LUSERUNKNOWN = 253;
    public const int RPL_LUSERCHANNELS = 254;
    public const int RPL_LUSERME = 255;
    public const int RPL_ADMINME = 256;
    public const int RPL_LOCALUSERS = 265;
    public const int RPL_GLOBALUSERS = 266;
    public const int RPL_WHOISCERTFP = 276;
    public const int RPL_WHOISSSL = 275;
    public const int RPL_WHOISBOT = 335;
    public const int RPL_WHOISSECURE = 671;
    public const int RPL_AWAY = 301;
    public const int RPL_USERHOST = 302;
    public const int RPL_ISON = 303;
    public const int RPL_UNAWAY = 305;
    public const int RPL_NOWAWAY = 306;
    public const int RPL_WHOISREGNICK = 307;
    public const int RPL_WHOISUSER = 311;
    public const int RPL_WHOISSERVER = 312;
    public const int RPL_WHOISOPERATOR = 313;
    public const int RPL_WHOWASUSER = 314;
    public const int RPL_ENDOFWHO = 315;
    public const int RPL_WHOISIDLE = 317;
    public const int RPL_ENDOFWHOIS = 318;
    public const int RPL_WHOISCHANNELS = 319;
    public const int RPL_WHOISSPECIAL = 320;
    public const int RPL_LISTSTART = 321;
    public const int RPL_LIST = 322;
    public const int RPL_LISTEND = 323;
    public const int RPL_CHANNELMODEIS = 324;
    public const int RPL_CREATIONTIME = 329;
    public const int RPL_WHOISACCOUNT = 330;
    public const int RPL_NOTOPIC = 331;
    public const int RPL_TOPIC = 332;
    public const int RPL_TOPICWHOTIME = 333;
    public const int RPL_WHOISACTUALLY = 338;
    public const int RPL_INVITING = 341;
    public const int RPL_INVITELIST = 346;
    public const int RPL_ENDOFINVITELIST = 347;
    public const int RPL_EXCEPTLIST = 348;
    public const int RPL_ENDOFEXCEPTLIST = 349;
    public const int RPL_VERSION = 351;
    public const int RPL_WHOREPLY = 352;
    public const int RPL_NAMREPLY = 353;
    public const int RPL_WHOSPCRPL = 354;
    public const int RPL_ENDOFNAMES = 366;
    public const int RPL_BANLIST = 367;
    public const int RPL_ENDOFBANLIST = 368;
    public const int RPL_ENDOFWHOWAS = 369;
    public const int RPL_INFO = 371;
    public const int RPL_MOTD = 372;
    public const int RPL_ENDOFINFO = 374;
    public const int RPL_MOTDSTART = 375;
    public const int RPL_ENDOFMOTD = 376;
    public const int RPL_WHOISHOST = 378;
    public const int RPL_WHOISMODES = 379;
    public const int RPL_YOUREOPER = 381;
    public const int RPL_REHASHING = 382;
    public const int RPL_TIME = 391;

    public const int ERR_UNKNOWNERROR = 400;
    public const int ERR_NOSUCHNICK = 401;
    public const int ERR_NOSUCHSERVER = 402;
    public const int ERR_NOSUCHCHANNEL = 403;
    public const int ERR_CANNOTSENDTOCHAN = 404;
    public const int ERR_TOOMANYCHANNELS = 405;
    public const int ERR_WASNOSUCHNICK = 406;
    public const int ERR_NOORIGIN = 409;
    public const int ERR_INVALIDCAPCMD = 410;
    public const int ERR_NORECIPIENT = 411;
    public const int ERR_NOTEXTTOSEND = 412;
    public const int ERR_INPUTTOOLONG = 417;
    public const int ERR_UNKNOWNCOMMAND = 421;
    public const int ERR_NOMOTD = 422;
    public const int ERR_NONICKNAMEGIVEN = 431;
    public const int ERR_ERRONEUSNICKNAME = 432;
    public const int ERR_NICKNAMEINUSE = 433;
    public const int ERR_NICKCOLLISION = 436;
    public const int ERR_UNAVAILRESOURCE = 437;
    public const int ERR_USERNOTINCHANNEL = 441;
    public const int ERR_NOTONCHANNEL = 442;
    public const int ERR_USERONCHANNEL = 443;
    public const int ERR_NOTREGISTERED = 451;
    public const int ERR_NEEDMOREPARAMS = 461;
    public const int ERR_ALREADYREGISTERED = 462;
    public const int ERR_PASSWDMISMATCH = 464;
    public const int ERR_YOUREBANNEDCREEP = 465;
    public const int ERR_CHANNELISFULL = 471;
    public const int ERR_UNKNOWNMODE = 472;
    public const int ERR_INVITEONLYCHAN = 473;
    public const int ERR_BANNEDFROMCHAN = 474;
    public const int ERR_BADCHANNELKEY = 475;
    public const int ERR_BADCHANMASK = 476;
    public const int ERR_NEEDREGGEDNICK = 477;
    public const int ERR_BANLISTFULL = 478;
    public const int ERR_NOPRIVILEGES = 481;
    public const int ERR_CHANOPRIVSNEEDED = 482;
    public const int ERR_NOOPERHOST = 491;
    public const int ERR_UMODEUNKNOWNFLAG = 501;
    public const int ERR_USERSDONTMATCH = 502;
    public const int ERR_HELPNOTFOUND = 524;

    public const int RPL_STARTTLS = 670;
    public const int ERR_STARTTLS = 691;

    public const int RPL_MONONLINE = 730;
    public const int RPL_MONOFFLINE = 731;
    public const int RPL_MONLIST = 732;
    public const int RPL_ENDOFMONLIST = 733;
    public const int ERR_MONLISTFULL = 734;

    public const int RPL_LOGGEDIN = 900;
    public const int RPL_LOGGEDOUT = 901;
    public const int ERR_NICKLOCKED = 902;
    public const int RPL_SASLSUCCESS = 903;
    public const int ERR_SASLFAIL = 904;
    public const int ERR_SASLTOOLONG = 905;
    public const int ERR_SASLABORTED = 906;
    public const int ERR_SASLALREADY = 907;
    public const int RPL_SASLMECHS = 908;

    /// <summary>Numerics that carry MOTD text.</summary>
    public static bool IsMotd(int numeric) =>
        numeric is RPL_MOTD or RPL_MOTDSTART or RPL_ENDOFMOTD or ERR_NOMOTD;

    /// <summary>Numerics emitted during the SASL exchange.</summary>
    public static bool IsSasl(int numeric) => numeric is >= RPL_LOGGEDIN and <= RPL_SASLMECHS;
}
