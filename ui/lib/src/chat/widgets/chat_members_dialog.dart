import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';

class ChatMemberItem {
  const ChatMemberItem({
    required this.account,
    required this.displayName,
    required this.isSelf,
    required this.isAgent,
  });

  final String account;
  final String displayName;
  final bool isSelf;
  final bool isAgent;
}

class ChatFriendCandidate {
  const ChatFriendCandidate({
    required this.account,
    required this.displayName,
    required this.handle,
    required this.atHandle,
  });

  final String account;
  final String displayName;
  final String handle;
  final String atHandle;
}

class ChatMembersDialog extends StatefulWidget {
  const ChatMembersDialog({
    super.key,
    required this.members,
    required this.candidates,
    required this.onAddMembers,
    required this.onRemoveMember,
  });

  final List<ChatMemberItem> members;
  final List<ChatFriendCandidate> candidates;
  final Future<void> Function(List<String> accounts) onAddMembers;
  final Future<void> Function(String account) onRemoveMember;

  @override
  State<ChatMembersDialog> createState() => _ChatMembersDialogState();
}

class _ChatMembersDialogState extends State<ChatMembersDialog> {
  final Set<String> _selected = {};
  bool _busy = false;

  Future<void> _add() async {
    if (_selected.isEmpty || _busy) return;
    setState(() => _busy = true);
    await widget.onAddMembers(_selected.toList(growable: false));
    if (mounted) Navigator.of(context).pop();
  }

  Future<void> _remove(String account) async {
    if (_busy) return;
    setState(() => _busy = true);
    await widget.onRemoveMember(account);
    if (mounted) Navigator.of(context).pop();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return AlertDialog(
      backgroundColor: c.surfaceCard,
      title: Text(
        'Members',
        style: UiType.textStyle(
          15,
          weight: FontWeight.w600,
          color: c.textStrong,
        ),
      ),
      content: SizedBox(
        width: 380,
        child: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: MainAxisSize.min,
            children: [
              for (final member in widget.members) ...[
                Row(
                  key: ValueKey('room-member:${member.account}'),
                  children: [
                    UiAvatar(name: member.displayName, size: 28),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        member.isSelf
                            ? '${member.displayName} (you)'
                            : member.displayName,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(13.5, color: c.textStrong),
                      ),
                    ),
                    if (member.isAgent)
                      Text(
                        'Assistant',
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      )
                    else if (!member.isSelf)
                      IconButton(
                        key: ValueKey('room-remove:${member.account}'),
                        tooltip: 'Remove from room',
                        icon: const Icon(LucideIcons.userMinus, size: 15),
                        onPressed: _busy
                            ? null
                            : () => unawaited(_remove(member.account)),
                      ),
                  ],
                ),
                Divider(height: 1, color: c.borderHairline),
              ],
              if (widget.candidates.isNotEmpty) ...[
                const SizedBox(height: 10),
                Text(
                  'Add people',
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
                for (final friend in widget.candidates)
                  CheckboxListTile(
                    key: ValueKey('room-add:${friend.account}'),
                    dense: true,
                    contentPadding: EdgeInsets.zero,
                    controlAffinity: ListTileControlAffinity.leading,
                    value: _selected.contains(friend.account),
                    title: Text(
                      friend.displayName,
                      style: UiType.textStyle(13.5, color: c.textStrong),
                    ),
                    subtitle: friend.handle.isEmpty
                        ? null
                        : Text(
                            friend.atHandle,
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                    onChanged: _busy
                        ? null
                        : (checked) => setState(() {
                            if (checked == true) {
                              _selected.add(friend.account);
                            } else {
                              _selected.remove(friend.account);
                            }
                          }),
                  ),
              ] else
                Padding(
                  padding: const EdgeInsets.only(top: 10),
                  child: Text(
                    'Everyone you know is already here.',
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: _busy ? null : () => Navigator.of(context).pop(),
          child: const Text('Close'),
        ),
        FilledButton(
          onPressed: _selected.isEmpty || _busy ? null : _add,
          child: Text(_busy ? 'Saving…' : 'Add'),
        ),
      ],
    );
  }
}
