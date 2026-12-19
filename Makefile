# Packs the submission: make zip NAME=Surname_A22B0123P
# Takes the committed files only, so builds, Library/ and logs never get in.

DOC = docs/dokumentace.pdf
STAGE = dist/stage
EDITOR_FILES = ':(exclude)*/.gitignore' ':(exclude)server/.clangd' ':(exclude)server/compile_flags.txt'

.PHONY: zip clean

zip: $(DOC)
	@test -n "$(NAME)" || { echo "Usage: make zip NAME=Surname_A22B0123P"; exit 1; }
	@git diff --quiet HEAD -- server client || echo "Warning: uncommitted changes in server/ or client/ are not packed"
	rm -rf $(STAGE) "dist/$(NAME).zip"
	mkdir -p $(STAGE)
	git archive --format=tar HEAD -- server client $(EDITOR_FILES) | tar -x -C $(STAGE)
	mv $(STAGE)/server $(STAGE)/server_src
	mv $(STAGE)/client $(STAGE)/client_src
	cp $(DOC) $(STAGE)/dokumentace.pdf
	cd $(STAGE) && zip -qrX "../$(NAME).zip" dokumentace.pdf server_src client_src
	rm -rf $(STAGE)
	@echo "Created dist/$(NAME).zip"

$(DOC):
	@echo "Missing $(DOC): write the documentation first"; exit 1

clean:
	rm -rf dist
